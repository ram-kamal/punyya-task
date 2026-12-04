using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using PHF.Client.Core.Http;
using PHF.Client.Core.Realtime;
using PHF.Client.Core.Storage;
using PHF.Client.Core.Sync;
using PHF.Client.Core.Telemetry;
using PHF.Client.Desktop.Telemetry;
using PHF.Client.Desktop.ViewModels;
using PHF.Client.Desktop.Utils;
using PHF.Core.DTOs;
using PHF.Core.Enums;

namespace PHF.Client.Desktop;

public partial class MainWindow : Window
{
    private readonly ApiClient _apiClient;
    private readonly TamperProofDatabase _database;
    private readonly ITelemetryEngine _engine;
    private readonly TelemetrySyncWorker _syncWorker;
    private readonly RealtimeClient _realtimeClient;

    private UserProfileDto? _currentUser;
    private string _stationId = "WFH-WORKSTATION";
    private Guid? _activeTaskId = null;
    private string? _activeTaskCode = null;
    private Guid? _modalTargetTaskId = null;
    private string? _stagedFilePath = null;
    private Guid? _reviewTargetLeaveId = null;
    private string _currentTab = "MY_DESK";

    private readonly ObservableCollection<TaskItemViewModel> _tasks = new();
    private readonly ObservableCollection<LeaveItemViewModel> _leaves = new();
    private readonly ObservableCollection<AdminWorkstationItemViewModel> _workforce = new();
    private readonly ObservableCollection<AdminTaskItemViewModel> _allTasks = new();
    private readonly ObservableCollection<AdminTimesheetRowViewModel> _timesheets = new();
    private readonly ObservableCollection<AdminLeaveApprovalViewModel> _adminLeaves = new();
    private readonly ObservableCollection<AdminStaffMemberViewModel> _allStaff = new();
    private readonly ObservableCollection<ParsedCsvTask> _parsedTasks = new();
    private readonly ObservableCollection<TaskBackupDto> _taskBackups = new();
    private readonly ObservableCollection<AdminAttendanceSummaryViewModel> _attendanceSummaries = new();
    private readonly ObservableCollection<AdminAttendanceDailyLogViewModel> _attendanceDailyLogs = new();
    private readonly ObservableCollection<AdminStaffPerformanceRowViewModel> _staffPerformances = new();
    private readonly ObservableCollection<AdminLeaveStaffSummaryViewModel> _leaveSummaries = new();

    public static readonly string CurrentAppVersion = 
        System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.4";
    private AppVersionDto? _availableUpdate = null;

    private string _reportSubTab = "attendance";
    private int _reportAttendanceMonth = DateTime.UtcNow.Month;
    private int _reportAttendanceYear = DateTime.UtcNow.Year;
    private bool _isDailyLogView = false;
    private string _reportPerfPeriod = "month";
    private string _reportLeavePeriod = "month";
    private MonthEndAttendanceReportDto? _lastAttendanceReport;
    private StaffPerformanceReportDto? _lastPerformanceReport;
    private LeaveReportDto? _lastLeaveReport;

    private Guid? _activeReminderBackupId = null;
    private int? _activeReminderMilestone = null;
    private List<StaffMemberDto> _staffMembers = new();
    private List<TaskResponseDto> _rawAdminTasks = new();
    private string _taskStatusFilter = "ALL";
    private string _taskSearchQuery = string.Empty;
    private string _staffStatusFilter = "ALL";
    private string _staffSearchQuery = string.Empty;
    private string _timesheetPeriod = "today";
    private Guid? _editStaffTargetId = null;
    private Guid? _resetPasswordTargetId = null;
    private string? _currentSessionPassword = null;
    private bool _isCheckingForUpdates = false;
    private bool _isDownloadingUpdate = false;
    private DateTime? _updateDismissedUntilUtc = null;

    private DispatcherTimer? _autoRefreshTimer;
    private int _autoRefreshTicks = 0;
    private DispatcherTimer? _toastDismissTimer;
    private DispatcherTimer? _shiftTimer;
    private DateTime? _shiftStartTime;
    private int _priorShiftSecondsToday = 0;

    private static string FormatHoursMinutes(int totalSeconds)
    {
        if (totalSeconds <= 0) return "0h 0m";
        var totalMinutes = totalSeconds / 60;
        var h = totalMinutes / 60;
        var m = totalMinutes % 60;
        return $"{h}h {m}m";
    }

    private bool IsAdminOrManager => _currentUser != null &&
        (_currentUser.Role.Equals("ADMIN", StringComparison.OrdinalIgnoreCase) ||
         _currentUser.Role.Equals("MANAGER", StringComparison.OrdinalIgnoreCase) ||
         _currentUser.Role.Equals("MONITOR", StringComparison.OrdinalIgnoreCase));

    public MainWindow()
    {
        InitializeComponent();

        TasksItemsControl.ItemsSource = _tasks;
        LeavesItemsControl.ItemsSource = _leaves;
        WorkforceItemsControl.ItemsSource = _workforce;
        AllTasksItemsControl.ItemsSource = _allTasks;
        TimesheetsItemsControl.ItemsSource = _timesheets;
        LeaveApprovalsItemsControl.ItemsSource = _adminLeaves;
        StaffItemsControl.ItemsSource = _allStaff;
        BulkImportItemsControl.ItemsSource = _parsedTasks;
        TaskBackupsItemsControl.ItemsSource = _taskBackups;
        AttendanceSummariesItemsControl.ItemsSource = _attendanceSummaries;
        AttendanceDailyLogsItemsControl.ItemsSource = _attendanceDailyLogs;
        PerformanceItemsControl.ItemsSource = _staffPerformances;
        LeaveReportItemsControl.ItemsSource = _leaveSummaries;

        try
        {
            if (CmbRepAttendanceMonth != null && CmbRepAttendanceMonth.Items.Count >= DateTime.UtcNow.Month)
            {
                CmbRepAttendanceMonth.SelectedIndex = DateTime.UtcNow.Month - 1;
            }
        }
        catch { }

        var defaultUrl = Environment.GetEnvironmentVariable("PHF_API_URL") ?? "https://punnya-api.onrender.com";
        _apiClient = new ApiClient(defaultUrl);
        _database = new TamperProofDatabase();

        // Platform-Adaptive Telemetry Engine: Windows Win32 vs macOS Cocoa/CoreGraphics
        _engine = TelemetryEngineFactory.Create(idleThresholdSeconds: 300);
        _syncWorker = new TelemetrySyncWorker(_database, _apiClient, _engine, syncIntervalSeconds: 30);
        _realtimeClient = new RealtimeClient(defaultUrl, () => _apiClient.AuthToken);

        // Hook engine telemetry updates
        _engine.FocusChanged += OnForegroundFocusChanged;
        _syncWorker.OnBatchSynced += OnBatchSynced;
        _syncWorker.OnUpdatePushReceived += OnHeartbeatUpdatePushReceived;
        _realtimeClient.OnTaskAssigned += OnRealtimeTaskAssigned;
        _realtimeClient.OnTaskStatusChanged += OnRealtimeTaskStatusChanged;
        _realtimeClient.OnWorkstationEventReceived += OnRealtimeWorkstationEventReceived;
        _realtimeClient.OnLeaveUpdated += OnRealtimeLeaveUpdated;
        _realtimeClient.OnConnectionStateChanged += OnRealtimeConnectionChanged;

        Opened += MainWindow_Opened;
        Activated += MainWindow_Activated;
        Closing += MainWindow_Closing;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => PerformFullAppShutdown();

        if (OperatingSystem.IsWindows())
        {
            try
            {
                Microsoft.Win32.SystemEvents.SessionEnding += (_, _) => PerformFullAppShutdown();
                Microsoft.Win32.SystemEvents.PowerModeChanged += OnSystemPowerModeChanged;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[SystemEvents] Register error: {ex.Message}");
            }
        }

        PropertyChanged += (sender, e) =>
        {
            if (e.Property == WindowStateProperty)
            {
                UpdateMaximizeButtonIcon();
            }
        };
    }

    private async void MainWindow_Opened(object? sender, EventArgs e)
    {
        try
        {
            ApplyPlatformChromeLayout();
            UpdateStationIdentifierFromWorkMode();
            ChkAutoLaunchStartup.IsChecked = WindowsStartupHelper.IsStartupEnabled();
            TxtAppVersionPill.Text = $"v{CurrentAppVersion}";

            // Load saved workstation credentials if remembered
            var (savedUser, savedPass, remember) = CredentialStorage.LoadCredentials();
            if (remember && !string.IsNullOrEmpty(savedUser))
            {
                TxtLoginEmail.Text = savedUser;
                TxtLoginPassword.Text = savedPass;
                ChkRememberCredentials.IsChecked = true;
            }
            else
            {
                TxtLoginEmail.Text = string.Empty;
                TxtLoginPassword.Text = string.Empty;
                ChkRememberCredentials.IsChecked = true;
            }

            if (!_apiClient.IsAuthenticated)
            {
                LoginModal.IsVisible = true;
            }
            else
            {
                await InitializeWorkstationSessionAsync();
            }

            // Check for application updates on startup
            _ = CheckForAppUpdatesAsync(showNoUpdateToast: false);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[MainWindow_Opened] Error: {ex.Message}");
        }
    }

    private async void MainWindow_Activated(object? sender, EventArgs e)
    {
        try
        {
            if (_apiClient.IsAuthenticated)
            {
                if (!_realtimeClient.IsConnected)
                {
                    _ = _realtimeClient.StartAsync(_stationId, _currentUser?.Id.ToString());
                }
                await CheckForAppUpdatesAsync(showNoUpdateToast: false);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[MainWindow_Activated] Error: {ex.Message}");
        }
    }

    private void ApplyPlatformChromeLayout()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            HeaderLeftStack.Margin = new Avalonia.Thickness(4, 0, 0, 0);
            HeaderRightStack.Margin = new Avalonia.Thickness(0, 0, 0, 0);
            TxtPlatformEdition.Text = "Windows 11 Mica";
            TxtTelemetryHook.Text = "Win32 & System Hook";
            Title = "Punnya Heart Desk — Workstation Desk & Management Console";
        }
        else
        {
            HeaderLeftStack.Margin = new Avalonia.Thickness(4, 0, 0, 0);
            HeaderRightStack.Margin = new Avalonia.Thickness(0, 0, 8, 0);
            TxtPlatformEdition.Text = "macOS Edition";
            TxtTelemetryHook.Text = "macOS CoreGraphics & Cocoa";
            Title = "Punnya Heart Desk — macOS Console";
        }
    }

    private void ChkAutoLaunchStartup_IsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        try
        {
            var enable = ChkAutoLaunchStartup.IsChecked == true;
            var ok = WindowsStartupHelper.SetStartup(enable);
            if (ok)
            {
                ShowToast("Startup Settings", enable ? "Auto-launch on Windows startup enabled." : "Auto-launch on Windows startup disabled.");
            }
            else
            {
                ChkAutoLaunchStartup.IsChecked = WindowsStartupHelper.IsStartupEnabled();
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[ChkAutoLaunchStartup] Error: {ex.Message}");
        }
    }

    private void UpdateMaximizeButtonIcon()
    {
    }

    private void UpdateStationIdentifierFromWorkMode()
    {
        var machine = Environment.MachineName.ToUpper();
        if (ChkWorkFromHome.IsChecked == true)
        {
            var cleanMachine = machine.Length > 12 ? machine[..12] : machine;
            _stationId = $"WFH-{cleanMachine}";
        }
        else
        {
            _stationId = machine;
        }

        TxtDevicePreview.Text = $"Paired Device: {_stationId}";
        TxtLoginStation.Text = _stationId;
    }

    private async Task InitializeWorkstationSessionAsync()
    {
        if (!string.IsNullOrWhiteSpace(_currentUser?.StationId))
        {
            _stationId = _currentUser.StationId;
        }

        var osName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "Windows" : "macOS";
        TxtUserInfo.Text = _currentUser?.FullName ?? $"{osName} Station";
        _engine.Start();

        _syncWorker.ConfigureUser(
            _currentUser?.Id.ToString() ?? Guid.NewGuid().ToString(),
            _currentUser?.FullName ?? $"{osName} Employee",
            _stationId);
        _syncWorker.Start();

        try
        {
            await _realtimeClient.StartAsync(_stationId, _currentUser?.Id.ToString());
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Realtime] Initial start failed: {ex.Message}");
        }

        // Configure Role-Based Views
        AdminNavBarBorder.IsVisible = true;
        RoleBadgeBorder.IsVisible = true;
        TxtUserRoleBadge.Text = _currentUser?.Role.Equals("MONITOR", StringComparison.OrdinalIgnoreCase) == true ? "VIEWER" : (_currentUser?.Role.ToUpper() ?? "STAFF");

        BtnTabWorkforce.IsVisible = IsAdminOrManager;
        BtnTabTasks.IsVisible = IsAdminOrManager;
        BtnTabStaff.IsVisible = IsAdminOrManager;
        BtnAdminDispatchQuick.IsVisible = IsAdminOrManager;

        if (IsAdminOrManager)
        {
            BtnTabTimesheets.Content = "⏱️ Timesheets";
            BtnTabLeaves.Content = "🏖️ Leave Approvals";
            BtnTabReports.Content = "📊 Reports & Audits";
            TxtRepHeaderTitle.Text = "Executive Reports & Enterprise Audits";
            TxtRepHeaderSubtitle.Text = "Authoritative month-end attendance audits, staff task velocity, and leave analytics";
            TxtTsHeaderTitle.Text = "Workforce Timesheets & Efficiency KPIs";
            TxtTsHeaderSubtitle.Text = "Itemized employee work shifts, active focus scoring, and automated compliance";
            TxtTsCard1Title.Text = "ACTIVE STATIONS";
            await LoadStaffDirectoryAsync(silent: true);
        }
        else
        {
            BtnTabTimesheets.Content = "⏱️ My Timesheet";
            BtnTabLeaves.Content = "🏖️ Leaves Center";
            BtnTabReports.Content = "📊 My Reports";
            TxtRepHeaderTitle.Text = "My Attendance, Performance & Leave Reports";
            TxtRepHeaderSubtitle.Text = "Review your personal month-end attendance logs, performance metrics, and leave balance audits";
            TxtTsHeaderTitle.Text = "My Personal Timesheet & Productivity Log";
            TxtTsHeaderSubtitle.Text = "Review your daily clock in/out logs, active vs idle hours, and tasks completed";
            TxtTsCard1Title.Text = "MY WORKSTATION";
            await SwitchToTabAsync("MY_DESK");
        }

        await LoadAssignedTasksAsync();
        await LoadCurrentShiftStatusAsync();
        _ = CheckForAppUpdatesAsync(showNoUpdateToast: false);

        _autoRefreshTimer?.Stop();
        _autoRefreshTicks = 0;
        _autoRefreshTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(20)
        };
        _autoRefreshTimer.Tick += async (_, _) =>
        {
            _autoRefreshTicks++;
            try
            {
                if (_currentTab == "MY_DESK")
                {
                    await LoadAssignedTasksAsync(silent: true);
                }
                else if (_currentTab == "WORKFORCE")
                {
                    await LoadWorkforceFleetAsync(silent: true);
                }

                if (!_realtimeClient.IsConnected && _apiClient.IsAuthenticated)
                {
                    _ = _realtimeClient.StartAsync(_stationId, _currentUser?.Id.ToString());
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AutoRefresh] Task refresh error: {ex.Message}");
            }

            // Periodic background check for updates (every 1 minute / 3 ticks)
            if (_autoRefreshTicks % 3 == 0)
            {
                try
                {
                    await CheckForAppUpdatesAsync(showNoUpdateToast: false);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[AutoRefresh] Update check error: {ex.Message}");
                }
            }
        };
        _autoRefreshTimer.Start();
    }

    #region Tab Navigation

    private async void BtnTabMyDesk_Click(object? sender, RoutedEventArgs e) => await SwitchToTabAsync("MY_DESK");
    private async void BtnTabWorkforce_Click(object? sender, RoutedEventArgs e) => await SwitchToTabAsync("WORKFORCE");
    private async void BtnTabTasks_Click(object? sender, RoutedEventArgs e) => await SwitchToTabAsync("TASKS");
    private async void BtnTabTimesheets_Click(object? sender, RoutedEventArgs e) => await SwitchToTabAsync("TIMESHEETS");
    private async void BtnOpenMyTimesheet_Click(object? sender, RoutedEventArgs e) => await SwitchToTabAsync("TIMESHEETS");
    private async void BtnTabLeaves_Click(object? sender, RoutedEventArgs e)
    {
        if (IsAdminOrManager)
        {
            await SwitchToTabAsync("LEAVES");
        }
        else
        {
            BtnOpenLeaveCenter_Click(sender, e);
        }
    }
    private async void BtnTabStaff_Click(object? sender, RoutedEventArgs e) => await SwitchToTabAsync("STAFF");
    private async void BtnTabReports_Click(object? sender, RoutedEventArgs e) => await SwitchToTabAsync("REPORTS");

    private async Task SwitchToTabAsync(string tabName)
    {
        _currentTab = tabName;

        // Reset tab button highlight styles
        SetTabButtonStyle(BtnTabMyDesk, tabName == "MY_DESK");
        SetTabButtonStyle(BtnTabWorkforce, tabName == "WORKFORCE");
        SetTabButtonStyle(BtnTabTasks, tabName == "TASKS");
        SetTabButtonStyle(BtnTabTimesheets, tabName == "TIMESHEETS");
        SetTabButtonStyle(BtnTabLeaves, tabName == "LEAVES");
        SetTabButtonStyle(BtnTabStaff, tabName == "STAFF");
        SetTabButtonStyle(BtnTabReports, tabName == "REPORTS");

        // Toggle Content Visibility
        ViewMyDesk.IsVisible = tabName == "MY_DESK";
        ViewWorkforce.IsVisible = tabName == "WORKFORCE";
        ViewTaskDispatch.IsVisible = tabName == "TASKS";
        ViewTimesheets.IsVisible = tabName == "TIMESHEETS";
        ViewLeaveApprovals.IsVisible = tabName == "LEAVES";
        ViewStaffDirectory.IsVisible = tabName == "STAFF";
        ViewReports.IsVisible = tabName == "REPORTS";

        // Load data on demand
        switch (tabName)
        {
            case "MY_DESK":
                await LoadAssignedTasksAsync(silent: true);
                break;
            case "WORKFORCE":
                await LoadWorkforceFleetAsync();
                break;
            case "TASKS":
                await LoadAllAdminTasksAsync();
                break;
            case "TIMESHEETS":
                await LoadTimesheetSummaryAsync();
                break;
            case "LEAVES":
                await LoadAdminLeavesAsync();
                break;
            case "STAFF":
                await LoadStaffDirectoryAsync();
                break;
            case "REPORTS":
                await LoadActiveReportAsync();
                break;
        }
    }

    private static void SetTabButtonStyle(Button btn, bool isActive)
    {
        btn.Classes.Clear();
        btn.Classes.Add(isActive ? "tabBtnActive" : "tabBtn");
    }

    #endregion

    #region Telemetry & Realtime Callbacks

    private void OnForegroundFocusChanged(string process, string title)
    {
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                TxtActiveApp.Text = $"Active App: {process}";
                TxtStatusBar.Text = $"Focus: {title} ({DateTime.Now:HH:mm:ss})";
            }
            catch { }
        });
    }

    private void OnBatchSynced(int count, DateTime syncedAt)
    {
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                TxtSyncInfo.Text = $"Synced {count} records ({syncedAt:HH:mm:ss})";
            }
            catch { }
        });
    }

    private void OnRealtimeConnectionChanged(bool isConnected)
    {
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                if (isConnected)
                {
                    TxtConnectionStatus.Text = "LIVE CONNECTED";
                    TxtConnectionStatus.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
                }
                else
                {
                    TxtConnectionStatus.Text = "RECONNECTING...";
                    TxtConnectionStatus.Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36));
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Realtime] Error handling OnRealtimeConnectionChanged: {ex.Message}");
            }
        });
    }

    private void OnRealtimeTaskAssigned(TaskResponseDto task)
    {
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                if (task == null) return;
                var title = string.IsNullOrWhiteSpace(task.Title) ? "New Task" : task.Title;
                ShowToast("📋 New Task Assigned", $"You have been assigned: {title}");
                await LoadAssignedTasksAsync(silent: true);
                if (IsAdminOrManager)
                {
                    await LoadAllAdminTasksAsync(silent: true);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Realtime] Error handling OnRealtimeTaskAssigned: {ex.Message}");
            }
        });
    }

    private void OnRealtimeTaskStatusChanged(Guid taskId, string newStatus, string? deliverableUrl)
    {
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                await LoadAssignedTasksAsync(silent: true);
                if (IsAdminOrManager)
                {
                    await LoadAllAdminTasksAsync(silent: true);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Realtime] Error handling OnRealtimeTaskStatusChanged: {ex.Message}");
            }
        });
    }

    private void OnRealtimeWorkstationEventReceived(LiveWorkstationEventDto evt)
    {
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                if (evt == null) return;

                if (evt.EventType == "APP_UPDATE")
                {
                    await CheckForAppUpdatesAsync(showNoUpdateToast: false, forceShow: true);
                    return;
                }

                if (evt.EventType != null && evt.EventType.StartsWith("LEAVE_"))
                {
                    await LoadLeaveHistoryAsync();
                    if (IsAdminOrManager)
                    {
                        await LoadAdminLeavesAsync(silent: true);
                    }
                    ShowToast("🏖️ Leave Request", evt.Details ?? "Leave update received");
                }
                else
                {
                    await LoadAssignedTasksAsync(silent: true);
                    if (IsAdminOrManager && _currentTab == "WORKFORCE")
                    {
                        await LoadWorkforceFleetAsync(silent: true);
                    }
                }
                TxtStatusBar.Text = $"Event: {evt.EventType} • {evt.Details}";
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Realtime] Error handling OnRealtimeWorkstationEventReceived: {ex.Message}");
            }
        });
    }

    private void OnRealtimeLeaveUpdated(LiveWorkstationEventDto evt)
    {
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                if (evt == null) return;
                ShowToast("🏖️ Leave Request Reviewed", evt.Details ?? "Your leave request was reviewed.");
                if (LeaveCenterModal.IsVisible)
                {
                    await LoadLeaveHistoryAsync();
                }
                if (IsAdminOrManager && _currentTab == "LEAVES")
                {
                    await LoadAdminLeavesAsync(silent: true);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Realtime] Error handling OnRealtimeLeaveUpdated: {ex.Message}");
            }
        });
    }

    #endregion

    #region Data Loading Methods

    private async Task LoadAssignedTasksAsync(bool silent = false)
    {
        try
        {
            var tasks = await _apiClient.GetAssignedTasksAsync(_currentUser?.Id, _stationId, includeUnassigned: true);

            _tasks.Clear();
            foreach (var t in tasks)
            {
                bool isActive = _activeTaskId == t.Id;
                _tasks.Add(new TaskItemViewModel(t, isActive));
            }

            if (!silent)
            {
                TxtStatusBar.Text = $"Tasks loaded ({_tasks.Count} active) at {DateTime.Now:HH:mm:ss}";
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Tasks] Load error: {ex.Message}");
            if (!silent)
            {
                TxtStatusBar.Text = "Connected to local workstation desk.";
            }
        }
    }

    private async Task LoadWorkforceFleetAsync(bool silent = false)
    {
        try
        {
            var stations = await _apiClient.GetWorkstationsStatusAsync();
            _workforce.Clear();

            int activeCount = 0;
            int idleCount = 0;

            foreach (var s in stations)
            {
                _workforce.Add(new AdminWorkstationItemViewModel(s));
                if (s.State.Equals("ACTIVE", StringComparison.OrdinalIgnoreCase)) activeCount++;
                else if (s.State.Equals("IDLE", StringComparison.OrdinalIgnoreCase)) idleCount++;
            }

            TxtFleetActiveCount.Text = activeCount.ToString();
            TxtFleetIdleCount.Text = idleCount.ToString();
            TxtFleetTotalCount.Text = stations.Count.ToString();

            if (!silent)
            {
                TxtStatusBar.Text = $"Fleet telemetry updated ({stations.Count} workstations) at {DateTime.Now:HH:mm:ss}";
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Workforce] Error: {ex.Message}");
        }
    }

    private async Task LoadAllAdminTasksAsync(bool silent = false)
    {
        try
        {
            var tasks = await _apiClient.GetAllTasksAsync();
            _rawAdminTasks = tasks;
            ApplyAdminTaskFilter();
            UpdateSelectedTasksCount();
            await CheckBackupRemindersAsync();

            if (!silent)
            {
                TxtStatusBar.Text = $"Workforce tasks updated ({tasks.Count} tasks) at {DateTime.Now:HH:mm:ss}";
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AllTasks] Error: {ex.Message}");
        }
    }

    private void ApplyAdminTaskFilter()
    {
        var filtered = _rawAdminTasks.AsEnumerable();

        if (_taskStatusFilter != "ALL")
        {
            filtered = filtered.Where(t => string.Equals(t.Status, _taskStatusFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(_taskSearchQuery))
        {
            var q = _taskSearchQuery.Trim();
            filtered = filtered.Where(t =>
                (t.Title != null && t.Title.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (t.TaskCode != null && t.TaskCode.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (t.AssignedToName != null && t.AssignedToName.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (t.Description != null && t.Description.Contains(q, StringComparison.OrdinalIgnoreCase)));
        }

        var list = filtered.ToList();
        _allTasks.Clear();
        foreach (var t in list)
        {
            _allTasks.Add(new AdminTaskItemViewModel(t));
        }

        TxtAdminTasksCount.Text = _rawAdminTasks.Count == list.Count
            ? $"All Workforce Tasks ({list.Count} total)"
            : $"Filtered Tasks ({list.Count} of {_rawAdminTasks.Count} total)";
    }

    private void TxtAdminTaskSearch_TextChanged(object? sender, TextChangedEventArgs e)
    {
        _taskSearchQuery = TxtAdminTaskSearch.Text ?? string.Empty;
        ApplyAdminTaskFilter();
    }

    private void BtnFilterTaskStatus_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string status)
        {
            _taskStatusFilter = status;

            BtnFilterTaskAll.Classes.Clear();
            BtnFilterTaskAll.Classes.Add(_taskStatusFilter == "ALL" ? "primary" : "glass");

            BtnFilterTaskInProgress.Classes.Clear();
            BtnFilterTaskInProgress.Classes.Add(_taskStatusFilter == "IN_PROGRESS" ? "primary" : "glass");

            BtnFilterTaskAssigned.Classes.Clear();
            BtnFilterTaskAssigned.Classes.Add(_taskStatusFilter == "ASSIGNED" ? "primary" : "glass");

            BtnFilterTaskCompleted.Classes.Clear();
            BtnFilterTaskCompleted.Classes.Add(_taskStatusFilter == "COMPLETED" ? "primary" : "glass");

            ApplyAdminTaskFilter();
        }
    }

    private void ChkAdminTaskItem_CheckedChanged(object? sender, RoutedEventArgs e)
    {
        UpdateSelectedTasksCount();
    }

    private void ChkAdminSelectAllTasks_CheckedChanged(object? sender, RoutedEventArgs e)
    {
        var isChecked = ChkAdminSelectAllTasks.IsChecked == true;
        foreach (var task in _allTasks)
        {
            task.IsSelected = isChecked;
        }
        UpdateSelectedTasksCount();
    }

    private void UpdateSelectedTasksCount()
    {
        var count = _allTasks.Count(t => t.IsSelected);
        if (count > 0)
        {
            BtnDeleteSelectedTasks.Content = $"🗑️ Delete Selected ({count})";
            BtnDeleteSelectedTasks.IsVisible = true;
        }
        else
        {
            BtnDeleteSelectedTasks.IsVisible = false;
        }
    }

    private async void BtnDeleteSelectedTasks_Click(object? sender, RoutedEventArgs e)
    {
        var selected = _allTasks.Where(t => t.IsSelected).Select(t => t.Id).ToList();
        if (selected.Count == 0) return;

        try
        {
            BtnDeleteSelectedTasks.IsEnabled = false;
            var res = await _apiClient.BulkDeleteTasksAsync(selected);
            ShowToast("🗑️ Tasks Deleted", $"Successfully deleted {res?.DeletedCount ?? selected.Count} selected tasks.");
            await LoadAllAdminTasksAsync(silent: true);
            await LoadAssignedTasksAsync(silent: true);
        }
        catch (Exception ex)
        {
            ShowToast("⚠️ Delete Failed", ex.Message);
        }
        finally
        {
            BtnDeleteSelectedTasks.IsEnabled = true;
            UpdateSelectedTasksCount();
        }
    }

    private void BtnOpenDeleteAllModal_Click(object? sender, RoutedEventArgs e)
    {
        TxtDeleteAllWarningMessage.Text = $"Are you sure you want to delete ALL {_allTasks.Count} tasks across all staff members? An automated 30-day backup snapshot will be preserved.";
        TxtDeleteAllStatus.Text = string.Empty;
        DeleteAllTasksModal.IsVisible = true;
    }

    private void BtnCloseDeleteAllModal_Click(object? sender, RoutedEventArgs e)
    {
        DeleteAllTasksModal.IsVisible = false;
    }

    private async void BtnConfirmDeleteAll_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            BtnConfirmDeleteAll.IsEnabled = false;
            TxtDeleteAllStatus.Text = "Creating backup snapshot and purging tasks...";

            var res = await _apiClient.DeleteAllTasksAsync();
            DeleteAllTasksModal.IsVisible = false;
            ShowToast("📦 All Tasks Deleted", $"Deleted {res?.DeletedCount ?? 0} tasks. A 30-day backup snapshot was created.");

            await LoadAllAdminTasksAsync(silent: true);
            await LoadAssignedTasksAsync(silent: true);
            await CheckBackupRemindersAsync();
        }
        catch (Exception ex)
        {
            TxtDeleteAllStatus.Text = $"Error: {ex.Message}";
            ShowToast("⚠️ Delete All Failed", ex.Message);
        }
        finally
        {
            BtnConfirmDeleteAll.IsEnabled = true;
        }
    }

    private async void BtnOpenBackupsModal_Click(object? sender, RoutedEventArgs e)
    {
        TaskBackupsModal.IsVisible = true;
        await LoadBackupsAsync();
    }

    private void BtnCloseBackupsModal_Click(object? sender, RoutedEventArgs e)
    {
        TaskBackupsModal.IsVisible = false;
    }

    private async Task LoadBackupsAsync()
    {
        try
        {
            var backups = await _apiClient.GetTaskBackupsAsync();
            _taskBackups.Clear();
            foreach (var b in backups)
            {
                _taskBackups.Add(b);
            }
            TxtEmptyBackups.IsVisible = _taskBackups.Count == 0;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Backups] Error loading: {ex.Message}");
        }
    }

    private async void BtnRestoreBackup_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is Guid backupId)
        {
            try
            {
                btn.IsEnabled = false;
                var res = await _apiClient.RestoreTaskBackupAsync(backupId);
                ShowToast("🎉 Backup Restored", $"Successfully restored {res?.RestoredCount ?? 0} tasks back into the system!");
                TaskBackupsModal.IsVisible = false;
                await LoadAllAdminTasksAsync(silent: true);
                await LoadAssignedTasksAsync(silent: true);
                await CheckBackupRemindersAsync();
            }
            catch (Exception ex)
            {
                ShowToast("⚠️ Restore Failed", ex.Message);
                btn.IsEnabled = true;
            }
        }
    }

    private async Task CheckBackupRemindersAsync()
    {
        try
        {
            var backups = await _apiClient.GetTaskBackupsAsync();
            var active = backups.FirstOrDefault(b => !b.IsRestored && !b.IsExpired && b.ActiveReminderMilestone.HasValue);
            if (active?.ActiveReminderMilestone is int milestone)
            {
                _activeReminderBackupId = active.Id;
                _activeReminderMilestone = milestone;
                TxtReminderTitle.Text = $"Task Backup Retention Reminder (Day {milestone} of 30)";
                TxtReminderSubtitle.Text = $"Snapshot contains {active.TaskCount} deleted tasks (created on {active.CreatedAt:yyyy-MM-dd HH:mm} UTC). Expiring in {active.RemainingDays} days. Would you like to restore them?";
                AdminBackupReminderBanner.IsVisible = true;
            }
            else
            {
                AdminBackupReminderBanner.IsVisible = false;
                _activeReminderBackupId = null;
                _activeReminderMilestone = null;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Reminder] Error: {ex.Message}");
        }
    }

    private async void BtnReminderRestore_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeReminderBackupId.HasValue)
        {
            try
            {
                var res = await _apiClient.RestoreTaskBackupAsync(_activeReminderBackupId.Value);
                ShowToast("🎉 Tasks Restored", $"Restored {res?.RestoredCount ?? 0} tasks from backup!");
                AdminBackupReminderBanner.IsVisible = false;
                await LoadAllAdminTasksAsync(silent: true);
                await LoadAssignedTasksAsync(silent: true);
            }
            catch (Exception ex)
            {
                ShowToast("⚠️ Restore Failed", ex.Message);
            }
        }
    }

    private async void BtnReminderDismiss_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeReminderBackupId.HasValue && _activeReminderMilestone.HasValue)
        {
            try
            {
                await _apiClient.DismissBackupReminderAsync(_activeReminderBackupId.Value, _activeReminderMilestone.Value);
            }
            catch { }
        }
        AdminBackupReminderBanner.IsVisible = false;
    }

    private async void BtnDeleteAdminTask_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is Guid taskId)
        {
            try
            {
                var ok = await _apiClient.DeleteTaskAsync(taskId);
                if (ok)
                {
                    ShowToast("🗑 Task Deleted", "Task removed from workforce board.");
                    await LoadAllAdminTasksAsync(silent: true);
                    await LoadAssignedTasksAsync(silent: true);
                }
                else
                {
                    ShowToast("⚠️ Delete Failed", "Could not remove task.");
                }
            }
            catch (Exception ex)
            {
                ShowToast("⚠️ Delete Failed", ex.Message);
            }
        }
    }

    private Guid? _activeEditingTaskId;

    private void BtnEditAdminTask_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is Guid taskId)
        {
            var taskVm = _allTasks.FirstOrDefault(t => t.Id == taskId);
            if (taskVm == null) return;

            _activeEditingTaskId = taskId;
            TxtEditTaskCodeDisplay.Text = taskVm.TaskCode;
            TxtEditTaskTitle.Text = taskVm.Title;
            TxtEditTaskDescription.Text = taskVm.Description == "—" ? "" : taskVm.Description;

            // Populate assignee combobox
            CmbEditTaskAssignee.Items.Clear();
            CmbEditTaskAssignee.Items.Add(new ComboBoxItem { Content = "Unassigned", Tag = null });
            int selectIdx = 0;
            int curIdx = 1;

            foreach (var staff in _allStaff)
            {
                var item = new ComboBoxItem
                {
                    Content = $"{staff.FullName} ({staff.Email})",
                    Tag = staff.Id
                };
                CmbEditTaskAssignee.Items.Add(item);
                if (staff.FullName.Equals(taskVm.AssigneeName, StringComparison.OrdinalIgnoreCase))
                {
                    selectIdx = curIdx;
                }
                curIdx++;
            }
            CmbEditTaskAssignee.SelectedIndex = selectIdx;

            // Priority
            foreach (var item in CmbEditTaskPriority.Items.OfType<ComboBoxItem>())
            {
                if ((string?)item.Tag == taskVm.Priority)
                {
                    CmbEditTaskPriority.SelectedItem = item;
                    break;
                }
            }

            // Status
            foreach (var item in CmbEditTaskStatus.Items.OfType<ComboBoxItem>())
            {
                if ((string?)item.Tag == taskVm.Status)
                {
                    CmbEditTaskStatus.SelectedItem = item;
                    break;
                }
            }

            // Due Date
            TxtEditTaskDueDate.Text = taskVm.Dto.DueDate.HasValue
                ? taskVm.Dto.DueDate.Value.ToString("yyyy-MM-dd HH:mm")
                : "";

            ChkEditTaskDeliverableRequired.IsChecked = taskVm.DeliverableRequired;
            TxtEditTaskError.IsVisible = false;
            EditTaskModal.IsVisible = true;
        }
    }

    private void BtnCancelEditTask_Click(object? sender, RoutedEventArgs e)
    {
        EditTaskModal.IsVisible = false;
        _activeEditingTaskId = null;
    }

    private async void BtnDeleteFromEditModal_Click(object? sender, RoutedEventArgs e)
    {
        if (!_activeEditingTaskId.HasValue) return;

        try
        {
            var ok = await _apiClient.DeleteTaskAsync(_activeEditingTaskId.Value);
            if (ok)
            {
                EditTaskModal.IsVisible = false;
                ShowToast("🗑 Task Removed", "Task was deleted from workforce board.");
                await LoadAllAdminTasksAsync(silent: true);
                await LoadAssignedTasksAsync(silent: true);
            }
            else
            {
                TxtEditTaskError.Text = "Failed to delete task.";
                TxtEditTaskError.IsVisible = true;
            }
        }
        catch (Exception ex)
        {
            TxtEditTaskError.Text = ex.Message;
            TxtEditTaskError.IsVisible = true;
        }
    }

    private async void BtnSaveEditTask_Click(object? sender, RoutedEventArgs e)
    {
        if (!_activeEditingTaskId.HasValue) return;

        var title = TxtEditTaskTitle.Text?.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            TxtEditTaskError.Text = "Task title is required.";
            TxtEditTaskError.IsVisible = true;
            return;
        }

        Guid? assignedTo = null;
        if (CmbEditTaskAssignee.SelectedItem is ComboBoxItem selStaff && selStaff.Tag is Guid staffId)
        {
            assignedTo = staffId;
        }

        var priority = (CmbEditTaskPriority.SelectedItem as ComboBoxItem)?.Tag as string ?? "MEDIUM";
        var status = (CmbEditTaskStatus.SelectedItem as ComboBoxItem)?.Tag as string ?? "ASSIGNED";

        DateTime? dueDate = null;
        if (!string.IsNullOrWhiteSpace(TxtEditTaskDueDate.Text))
        {
            if (DateTime.TryParse(TxtEditTaskDueDate.Text.Trim(), out var parsedDate))
            {
                dueDate = parsedDate;
            }
        }

        try
        {
            var request = new UpdateTaskRequest
            {
                Title = title,
                Description = TxtEditTaskDescription.Text?.Trim(),
                AssignedTo = assignedTo,
                Priority = priority,
                Status = status,
                DueDate = dueDate,
                DeliverableRequired = ChkEditTaskDeliverableRequired.IsChecked ?? true
            };

            var updated = await _apiClient.UpdateTaskAsync(_activeEditingTaskId.Value, request);
            if (updated != null)
            {
                EditTaskModal.IsVisible = false;
                ShowToast("✓ Task Updated", $"{updated.TaskCode} updated successfully.");
                await LoadAllAdminTasksAsync(silent: true);
                await LoadAssignedTasksAsync(silent: true);
            }
            else
            {
                TxtEditTaskError.Text = "Could not update task.";
                TxtEditTaskError.IsVisible = true;
            }
        }
        catch (Exception ex)
        {
            TxtEditTaskError.Text = ex.Message;
            TxtEditTaskError.IsVisible = true;
        }
    }

    private async Task LoadTimesheetSummaryAsync(bool silent = false)
    {
        try
        {
            var summary = await _apiClient.GetTimesheetSummaryAsync(_timesheetPeriod);
            _timesheets.Clear();

            if (summary != null)
            {
                if (IsAdminOrManager)
                {
                    TxtTsActiveStations.Text = summary.ActiveStationsCount.ToString();
                }
                else
                {
                    TxtTsActiveStations.Text = !string.IsNullOrWhiteSpace(_currentUser?.StationId) ? _currentUser.StationId : "ONLINE";
                }
                TxtTsTotalHours.Text = $"{summary.TotalHoursLoggedToday:F1}h";
                TxtTsAvgFocus.Text = $"{summary.AverageEfficiencyPercentage:F0}%";
                TxtTsActiveTasks.Text = summary.TasksInProgressCount.ToString();

                foreach (var row in summary.Rows)
                {
                    _timesheets.Add(new AdminTimesheetRowViewModel(row));
                }
            }

            if (!silent)
            {
                TxtStatusBar.Text = $"Timesheet metrics loaded ({_timesheetPeriod}) at {DateTime.Now:HH:mm:ss}";
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Timesheets] Error: {ex.Message}");
        }
    }

    private async void BtnTimesheetPeriod_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string period)
        {
            _timesheetPeriod = period;

            BtnTsFilterToday.Classes.Clear();
            BtnTsFilterToday.Classes.Add(_timesheetPeriod == "today" ? "primary" : "glass");

            BtnTsFilterWeek.Classes.Clear();
            BtnTsFilterWeek.Classes.Add(_timesheetPeriod == "week" ? "primary" : "glass");

            BtnTsFilterMonth.Classes.Clear();
            BtnTsFilterMonth.Classes.Add(_timesheetPeriod == "month" ? "primary" : "glass");

            await LoadTimesheetSummaryAsync(silent: true);
        }
    }

    private async Task LoadAdminLeavesAsync(bool silent = false)
    {
        try
        {
            var leaves = await _apiClient.GetAllLeavesAsync();
            _adminLeaves.Clear();

            foreach (var l in leaves)
            {
                _adminLeaves.Add(new AdminLeaveApprovalViewModel(l));
            }

            if (!silent)
            {
                TxtStatusBar.Text = $"Leave applications updated ({leaves.Count} records) at {DateTime.Now:HH:mm:ss}";
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AdminLeaves] Error: {ex.Message}");
        }
    }

    private async Task LoadStaffDirectoryAsync(bool silent = false)
    {
        try
        {
            var staff = await _apiClient.GetAllStaffAsync();
            _staffMembers = staff;
            ApplyStaffFilter();

            PopulateDispatchAssigneeDropdown();

            if (!silent)
            {
                TxtStatusBar.Text = $"Staff directory updated ({staff.Count} members) at {DateTime.Now:HH:mm:ss}";
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Staff] Error: {ex.Message}");
        }
    }

    private void ApplyStaffFilter()
    {
        var filtered = _staffMembers.AsEnumerable();

        if (_staffStatusFilter == "ACTIVE")
        {
            filtered = filtered.Where(s => s.IsActive);
        }
        else if (_staffStatusFilter == "SUSPENDED")
        {
            filtered = filtered.Where(s => !s.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(_staffSearchQuery))
        {
            var q = _staffSearchQuery.Trim();
            filtered = filtered.Where(s =>
                (s.FullName != null && s.FullName.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (s.Email != null && s.Email.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (s.Username != null && s.Username.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (s.Role != null && s.Role.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (s.StationId != null && s.StationId.Contains(q, StringComparison.OrdinalIgnoreCase)));
        }

        _allStaff.Clear();
        foreach (var s in filtered)
        {
            _allStaff.Add(new AdminStaffMemberViewModel(s));
        }
    }

    private void TxtStaffSearch_TextChanged(object? sender, TextChangedEventArgs e)
    {
        _staffSearchQuery = TxtStaffSearch.Text ?? string.Empty;
        ApplyStaffFilter();
    }

    private void BtnFilterStaffStatus_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string status)
        {
            _staffStatusFilter = status;

            BtnFilterStaffAll.Classes.Clear();
            BtnFilterStaffAll.Classes.Add(_staffStatusFilter == "ALL" ? "primary" : "glass");

            BtnFilterStaffActive.Classes.Clear();
            BtnFilterStaffActive.Classes.Add(_staffStatusFilter == "ACTIVE" ? "primary" : "glass");

            BtnFilterStaffSuspended.Classes.Clear();
            BtnFilterStaffSuspended.Classes.Add(_staffStatusFilter == "SUSPENDED" ? "primary" : "glass");

            ApplyStaffFilter();
        }
    }

    private void PopulateDispatchAssigneeDropdown()
    {
        var items = new List<ComboBoxItem>
        {
            new() { Content = "Unassigned (Team Pool)", Tag = "" }
        };

        foreach (var s in _staffMembers.OrderBy(m => m.FullName))
        {
            items.Add(new ComboBoxItem
            {
                Content = $"{s.FullName} ({s.Role} • {s.WorkMode})",
                Tag = s.Id.ToString()
            });
        }

        CmbDispatchAssignee.ItemsSource = items;
        CmbDispatchAssignee.SelectedIndex = 0;
    }

    #endregion

    #region Authentication & Shift Management

    private async void BtnDoLogin_Click(object? sender, RoutedEventArgs e)
    {
        TxtLoginError.IsVisible = false;
        var email = TxtLoginEmail.Text?.Trim() ?? "";
        var password = TxtLoginPassword.Text ?? "";

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            TxtLoginError.Text = "Please enter both email and password.";
            TxtLoginError.IsVisible = true;
            return;
        }

        BtnDoLogin.IsEnabled = false;
        BtnDoLogin.Content = "Signing In & Clocking In...";

        try
        {
            var response = await _apiClient.LoginAsync(email, password);
            if (response != null && response.User != null)
            {
                _currentUser = response.User;
                _currentSessionPassword = password;
                SetPasswordMask(TxtLoginPassword, BtnToggleLoginPassword, masked: true, "👁 Show", "🙈 Hide");

                // Sync work mode and station identifier with user profile
                bool isRemoteWfh = _currentUser.WorkMode == "REMOTE_WFH" || _currentUser.WorkMode == "HYBRID";
                ChkWorkFromHome.IsChecked = isRemoteWfh;

                if (!string.IsNullOrWhiteSpace(_currentUser.StationId))
                {
                    _stationId = _currentUser.StationId;
                }
                else
                {
                    UpdateStationIdentifierFromWorkMode();
                }

                // Save or clear credentials based on "Remember" checkbox
                if (ChkRememberCredentials.IsChecked == true)
                {
                    CredentialStorage.SaveCredentials(email, password, true);
                }
                else
                {
                    CredentialStorage.ClearCredentials();
                }

                LoginModal.IsVisible = false;

                // Automatic Shift Clock In
                await ClockInInternalAsync();
                await InitializeWorkstationSessionAsync();
            }
            else
            {
                TxtLoginError.Text = "Invalid username or password.";
                TxtLoginError.IsVisible = true;
            }
        }
        catch (Exception ex)
        {
            TxtLoginError.Text = $"Connection error: {ex.Message}";
            TxtLoginError.IsVisible = true;
        }
        finally
        {
            BtnDoLogin.IsEnabled = true;
            BtnDoLogin.Content = "Clock In & Launch Desk";
        }
    }

    private async void BtnClockToggle_Click(object? sender, RoutedEventArgs e)
    {
        if (TxtShiftState.Text == "Clocked In")
        {
            await ClockOutInternalAsync();
        }
        else
        {
            await ClockInInternalAsync();
        }
    }

    private async Task ClockInInternalAsync()
    {
        try
        {
            var res = await _apiClient.ClockInAsync(_stationId);
            TxtShiftState.Text = "Clocked In";
            TxtShiftState.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
            BtnClockToggle.Content = "Clock Out";
            BtnClockToggle.Classes.Clear();
            BtnClockToggle.Classes.Add("primary");

            if (res != null && res.ClockIn != default)
            {
                _shiftStartTime = res.ClockIn;
                _priorShiftSecondsToday = res.PriorSecondsToday;
                var localClockIn = res.ClockIn.ToLocalTime();
                var combinedSeconds = _priorShiftSecondsToday + Math.Max(0, (int)(DateTime.UtcNow - res.ClockIn).TotalSeconds);
                TxtShiftHours.Text = $"Shift Started: {localClockIn:hh:mm tt} (Total Today: {FormatHoursMinutes(combinedSeconds)})";
            }
            else
            {
                _shiftStartTime = DateTime.UtcNow;
                _priorShiftSecondsToday = 0;
                TxtShiftHours.Text = $"Shift Started: {DateTime.Now:hh:mm tt}";
            }

            ShiftClockBadge.IsVisible = true;
            var elapsed = TimeSpan.FromSeconds(_priorShiftSecondsToday) + (DateTime.UtcNow - _shiftStartTime.Value);
            TxtShiftDigitalClock.Text = $"{(int)elapsed.TotalHours:D2}:{elapsed.Minutes:D2}:{elapsed.Seconds:D2}";
            StartShiftClock();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Shift] Clock-in error: {ex.Message}");
        }
    }

    private async Task ClockOutInternalAsync()
    {
        try
        {
            try
            {
                await _syncWorker.SyncPendingBatchAsync();
            }
            catch { }

            var res = await _apiClient.ClockOutAsync(_stationId);
            TxtShiftState.Text = "Clocked Out";
            TxtShiftState.Foreground = new SolidColorBrush(Color.FromRgb(245, 158, 11));
            BtnClockToggle.Content = "Clock In";
            BtnClockToggle.Classes.Clear();
            BtnClockToggle.Classes.Add("accentGreen");

            StopShiftClock();

            if (res != null)
            {
                _priorShiftSecondsToday = res.TotalSecondsToday;
                var totalCombined = TimeSpan.FromSeconds(res.TotalSecondsToday);
                TxtShiftHours.Text = $"Clocked out at {DateTime.Now:hh:mm tt} (Total Today: {res.TotalTimeFormatted})";
                TxtShiftDigitalClock.Text = $"{(int)totalCombined.TotalHours:D2}:{totalCombined.Minutes:D2}:{totalCombined.Seconds:D2}";
                ShiftClockBadge.IsVisible = true;
            }
            else
            {
                TxtShiftHours.Text = $"Clocked out at {DateTime.Now:hh:mm tt}";
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Shift] Clock-out error: {ex.Message}");
        }
    }

    private async Task LoadCurrentShiftStatusAsync()
    {
        try
        {
            var shift = await _apiClient.GetCurrentShiftAsync();
            if (shift != null)
            {
                _priorShiftSecondsToday = shift.PriorSecondsToday;

                if (shift.Status == "ACTIVE")
                {
                    TxtShiftState.Text = "Clocked In";
                    TxtShiftState.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
                    BtnClockToggle.Content = "Clock Out";
                    BtnClockToggle.Classes.Clear();
                    BtnClockToggle.Classes.Add("primary");

                    _shiftStartTime = shift.ClockIn;
                    var localClockIn = shift.ClockIn.ToLocalTime();
                    var totalElapsed = TimeSpan.FromSeconds(_priorShiftSecondsToday) + (DateTime.UtcNow - _shiftStartTime.Value);
                    TxtShiftHours.Text = $"Shift Started: {localClockIn:hh:mm tt} (Total Today: {FormatHoursMinutes((int)totalElapsed.TotalSeconds)})";
                    TxtShiftDigitalClock.Text = $"{(int)totalElapsed.TotalHours:D2}:{totalElapsed.Minutes:D2}:{totalElapsed.Seconds:D2}";
                    ShiftClockBadge.IsVisible = true;
                    StartShiftClock();
                }
                else if (shift.TotalSecondsToday > 0)
                {
                    TxtShiftState.Text = "Clocked Out";
                    TxtShiftState.Foreground = new SolidColorBrush(Color.FromRgb(245, 158, 11));
                    BtnClockToggle.Content = "Clock In";
                    BtnClockToggle.Classes.Clear();
                    BtnClockToggle.Classes.Add("accentGreen");

                    var totalElapsed = TimeSpan.FromSeconds(shift.TotalSecondsToday);
                    TxtShiftHours.Text = $"Logged Today: {shift.TotalTimeFormatted}";
                    TxtShiftDigitalClock.Text = $"{(int)totalElapsed.TotalHours:D2}:{totalElapsed.Minutes:D2}:{totalElapsed.Seconds:D2}";
                    ShiftClockBadge.IsVisible = true;
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Shift] LoadCurrentShiftStatus error: {ex.Message}");
        }
    }

    private DateTime? _lastTickUtc;
    private DateTime? _sleepEnteredUtc;

    private void OnSystemPowerModeChanged(object? sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode == Microsoft.Win32.PowerModes.Suspend)
        {
            _sleepEnteredUtc = DateTime.UtcNow;
        }
        else if (e.Mode == Microsoft.Win32.PowerModes.Resume)
        {
            var now = DateTime.UtcNow;
            if (_shiftStartTime.HasValue)
            {
                var totalShiftElapsed = now - _shiftStartTime.Value;
                var sleepDuration = _sleepEnteredUtc.HasValue ? (now - _sleepEnteredUtc.Value) : TimeSpan.Zero;

                if (totalShiftElapsed.TotalHours >= 12.0 || sleepDuration.TotalHours >= 12.0)
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
                    {
                        await ClockOutInternalAsync();
                        ShowToast("Shift Auto-Closed", "System resumed after 12+ hours. Shift has been automatically clocked out.");
                    });
                }
            }
        }
    }

    private void StartShiftClock()
    {
        _shiftTimer?.Stop();
        _lastTickUtc = DateTime.UtcNow;
        _shiftTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _shiftTimer.Tick += async (_, _) =>
        {
            if (_shiftStartTime.HasValue)
            {
                var now = DateTime.UtcNow;
                var currentSessionElapsed = now - _shiftStartTime.Value;

                // 1. Shift duration reached or exceeded 12 hours -> auto clock out
                if (currentSessionElapsed.TotalHours >= 12.0)
                {
                    await ClockOutInternalAsync();
                    ShowToast("Shift Auto-Closed", "Your shift reached the 12-hour limit and was automatically clocked out.");
                    return;
                }

                // 2. System sleep/hibernation gap exceeded 12 hours -> auto clock out
                if (_lastTickUtc.HasValue && (now - _lastTickUtc.Value).TotalHours >= 12.0)
                {
                    await ClockOutInternalAsync();
                    ShowToast("Shift Auto-Closed", "System sleep exceeded 12 hours. Shift was automatically clocked out.");
                    return;
                }

                _lastTickUtc = now;
                var totalCombinedElapsed = TimeSpan.FromSeconds(_priorShiftSecondsToday) + currentSessionElapsed;
                TxtShiftDigitalClock.Text = $"{(int)totalCombinedElapsed.TotalHours:D2}:{totalCombinedElapsed.Minutes:D2}:{totalCombinedElapsed.Seconds:D2}";
                
                var localClockIn = _shiftStartTime.Value.ToLocalTime();
                TxtShiftHours.Text = $"Shift Started: {localClockIn:hh:mm tt} (Total Today: {FormatHoursMinutes((int)totalCombinedElapsed.TotalSeconds)})";
            }
        };
        _shiftTimer.Start();
    }

    private void StopShiftClock()
    {
        _shiftTimer?.Stop();
        _shiftTimer = null;
        ShiftClockBadge.IsVisible = false;
    }

    #endregion

    #region Task Item Actions & Deliverables

    private async void BtnStartPauseTask_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is Guid taskId)
        {
            var target = _tasks.FirstOrDefault(t => t.Id == taskId);
            if (target == null) return;

            if (_activeTaskId == taskId)
            {
                // Pause task
                _activeTaskId = null;
                _activeTaskCode = null;
                target.IsCurrentActive = false;
                _engine.SetCurrentTask(null, null);
                TxtActiveTaskBadge.Text = "No task linked";

                try
                {
                    await _apiClient.UpdateTaskStatusAsync(taskId, TaskItemStatus.ASSIGNED.ToString());
                }
                catch { }

                ShowToast("Task Paused", $"Paused tracking for {target.TaskCode}");
            }
            else
            {
                // Start or switch to this task
                foreach (var t in _tasks) t.IsCurrentActive = false;
                target.IsCurrentActive = true;
                _activeTaskId = target.Id;
                _activeTaskCode = target.TaskCode;

                _engine.SetCurrentTask(target.Id, target.TaskCode);
                TxtActiveTaskBadge.Text = $"Linked: {target.TaskCode}";

                try
                {
                    await _apiClient.UpdateTaskStatusAsync(taskId, TaskItemStatus.IN_PROGRESS.ToString());
                }
                catch { }

                ShowToast("Task Active", $"Now tracking {target.TaskCode}: {target.Title}");
            }
        }
    }

    private void BtnViewDeliverable_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is Guid taskId)
        {
            var personalTask = _tasks.FirstOrDefault(t => t.Id == taskId)?.Dto;
            var adminTask = _allTasks.FirstOrDefault(t => t.Id == taskId)?.Dto;
            var task = personalTask ?? adminTask;

            if (task == null) return;

            string targetUrl;
            if (!string.IsNullOrWhiteSpace(task.DeliverableUrl) &&
                (task.DeliverableUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                 task.DeliverableUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
            {
                targetUrl = task.DeliverableUrl;
            }
            else
            {
                var baseUri = _apiClient.BaseUrl.TrimEnd('/');
                targetUrl = $"{baseUri}/api/v1/tasks/{task.Id}/deliverable";
            }

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = targetUrl,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                ShowToast("⚠️ Deliverable Link", ex.Message);
            }
        }
    }

    private void BtnAttachDeliverable_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is Guid taskId)
        {
            _modalTargetTaskId = taskId;
            _stagedFilePath = null;
            TxtSelectedFilePath.Text = "No file selected";
            TxtDeliverableUrlInput.Text = "";
            AttachDeliverableModal.IsVisible = true;
        }
    }

    private async void BtnBrowseFile_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select Work Deliverable Proof",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("All Supported Formats")
                    {
                        Patterns = new[]
                        {
                            "*.png", "*.jpg", "*.jpeg", "*.gif", "*.webp", "*.bmp", "*.svg", "*.ico", "*.tiff", "*.tif", "*.heic", "*.heif", "*.avif",
                            "*.mp4", "*.mkv", "*.mov", "*.avi", "*.wmv", "*.webm", "*.flv", "*.m4v", "*.3gp", "*.mpeg", "*.mpg",
                            "*.zip", "*.rar", "*.7z", "*.tar", "*.gz",
                            "*.docx", "*.doc", "*.xlsx", "*.xls", "*.csv", "*.pptx", "*.ppt", "*.pdf", "*.txt", "*.rtf", "*.json", "*.xml",
                            "*.mp3", "*.wav", "*.m4a", "*.aac", "*.ogg"
                        }
                    },
                    new FilePickerFileType("Images (*.png, *.jpg, *.jpeg, *.gif, *.webp, *.svg)")
                    {
                        Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.gif", "*.webp", "*.bmp", "*.svg", "*.ico", "*.tiff", "*.tif", "*.heic", "*.avif" }
                    },
                    new FilePickerFileType("Videos (*.mp4, *.mkv, *.mov, *.avi, *.webm)")
                    {
                        Patterns = new[] { "*.mp4", "*.mkv", "*.mov", "*.avi", "*.wmv", "*.webm", "*.flv", "*.m4v", "*.3gp" }
                    },
                    new FilePickerFileType("Documents (*.pdf, *.docx, *.doc, *.xlsx, *.xls, *.pptx, *.txt)")
                    {
                        Patterns = new[] { "*.pdf", "*.docx", "*.doc", "*.xlsx", "*.xls", "*.csv", "*.pptx", "*.ppt", "*.txt", "*.rtf", "*.json" }
                    },
                    new FilePickerFileType("Archives (*.zip, *.rar, *.7z, *.tar, *.gz)")
                    {
                        Patterns = new[] { "*.zip", "*.rar", "*.7z", "*.tar", "*.gz" }
                    },
                    new FilePickerFileType("All Files (*.*)")
                    {
                        Patterns = new[] { "*.*" }
                    }
                }
            });

            if (files.Count > 0)
            {
                _stagedFilePath = files[0].TryGetLocalPath() ?? (files[0].Path.IsFile ? files[0].Path.LocalPath : null);
                if (!string.IsNullOrWhiteSpace(_stagedFilePath) && File.Exists(_stagedFilePath))
                {
                    var fileInfo = new FileInfo(_stagedFilePath);
                    var sizeText = fileInfo.Length > 1024 * 1024 
                        ? $"{Math.Round(fileInfo.Length / (1024.0 * 1024.0), 1)} MB" 
                        : $"{fileInfo.Length / 1024} KB";
                    TxtSelectedFilePath.Text = $"Selected: {fileInfo.Name} ({sizeText})";
                }
                else
                {
                    TxtSelectedFilePath.Text = $"Selected: {files[0].Name}";
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Deliverable] Browse file error: {ex.Message}");
            ShowToast("⚠️ File Selection Error", ex.Message);
            TxtSelectedFilePath.Text = $"⚠️ Error: {ex.Message}";
        }
    }

    private void BtnCancelDeliverable_Click(object? sender, RoutedEventArgs e)
    {
        AttachDeliverableModal.IsVisible = false;
        _modalTargetTaskId = null;
        _stagedFilePath = null;
    }

    private async void BtnSaveDeliverable_Click(object? sender, RoutedEventArgs e)
    {
        if (!_modalTargetTaskId.HasValue) return;

        var url = TxtDeliverableUrlInput.Text?.Trim();
        var hasValidFile = !string.IsNullOrWhiteSpace(_stagedFilePath) && File.Exists(_stagedFilePath);
        var hasValidUrl = !string.IsNullOrWhiteSpace(url);

        if (!hasValidFile && !hasValidUrl)
        {
            TxtSelectedFilePath.Text = "⚠️ Please select a file or enter an external URL.";
            return;
        }

        try
        {
            if (hasValidUrl)
            {
                await _apiClient.AttachDeliverableLinkAsync(_modalTargetTaskId.Value, url!, "External Proof Link");
            }
            else if (hasValidFile)
            {
                TxtSelectedFilePath.Text = "⏳ Uploading deliverable proof (1m 30s timeout)...";
                await _apiClient.UploadDeliverableAsync(_modalTargetTaskId.Value, _stagedFilePath!);
            }

            AttachDeliverableModal.IsVisible = false;
            _stagedFilePath = null;
            _modalTargetTaskId = null;
            ShowToast("✓ Deliverable Attached", "Work proof recorded. You may now complete this task.");
            await LoadAssignedTasksAsync(silent: true);
            if (IsAdminOrManager)
            {
                await LoadAllAdminTasksAsync(silent: true);
            }
        }
        catch (OperationCanceledException)
        {
            TxtSelectedFilePath.Text = "⚠️ Upload timed out after 1 minute 30 seconds.";
            ShowToast("⚠️ Upload Timeout", "Upload exceeded the 90-second limit. Please verify network speed.");
        }
        catch (Exception ex)
        {
            TxtSelectedFilePath.Text = $"Upload failed: {ex.Message}";
            ShowToast("⚠️ Upload Failed", ex.Message);
        }
    }

    private async void BtnMarkCompleted_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is Guid taskId)
        {
            try
            {
                await _apiClient.UpdateTaskStatusAsync(taskId, "COMPLETED");
                if (_activeTaskId == taskId)
                {
                    _activeTaskId = null;
                    _activeTaskCode = null;
                    _engine.SetCurrentTask(null, null);
                    TxtActiveTaskBadge.Text = "No task linked";
                }

                ShowToast("🎉 Task Completed", "Marked complete and submitted for manager review.");
                await LoadAssignedTasksAsync(silent: true);
                if (IsAdminOrManager)
                {
                    await LoadAllAdminTasksAsync(silent: true);
                }
            }
            catch (Exception ex)
            {
                TxtStatusBar.Text = $"Failed to complete task: {ex.Message}";
            }
        }
    }

    #endregion

    #region Admin Management Console Actions

    private void BtnOpenDispatchModal_Click(object? sender, RoutedEventArgs e)
    {
        TxtDispatchTitle.Text = "";
        TxtDispatchDescription.Text = "";
        TxtDispatchDueDate.Text = "";
        TxtDispatchError.IsVisible = false;
        ChkDispatchDeliverableRequired.IsChecked = true;
        DispatchTaskModal.IsVisible = true;
    }

    private void BtnCancelDispatch_Click(object? sender, RoutedEventArgs e)
    {
        DispatchTaskModal.IsVisible = false;
    }

    private async void BtnSubmitDispatch_Click(object? sender, RoutedEventArgs e)
    {
        TxtDispatchError.IsVisible = false;
        var title = TxtDispatchTitle.Text?.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            TxtDispatchError.Text = "Please enter a task title.";
            TxtDispatchError.IsVisible = true;
            return;
        }

        var description = TxtDispatchDescription.Text?.Trim();
        var priorityItem = CmbDispatchPriority.SelectedItem as ComboBoxItem;
        var priority = priorityItem?.Tag?.ToString() ?? "MEDIUM";
        var deliverableReq = ChkDispatchDeliverableRequired.IsChecked == true;

        Guid? assignedTo = null;
        if (CmbDispatchAssignee.SelectedItem is ComboBoxItem assigneeItem &&
            assigneeItem.Tag is string assigneeStr &&
            Guid.TryParse(assigneeStr, out var assignedGuid))
        {
            assignedTo = assignedGuid;
        }

        DateTime? dueDate = null;
        if (DateTime.TryParse(TxtDispatchDueDate.Text?.Trim(), out var parsedDue))
        {
            dueDate = parsedDue;
        }

        try
        {
            var request = new CreateTaskRequest
            {
                Title = title,
                Description = description,
                Priority = priority,
                AssignedTo = assignedTo,
                DeliverableRequired = deliverableReq,
                DueDate = dueDate
            };

            await _apiClient.CreateTaskAsync(request);
            DispatchTaskModal.IsVisible = false;
            ShowToast("🚀 Task Dispatched", $"Created: {title}");

            await LoadAllAdminTasksAsync(silent: true);
            await LoadAssignedTasksAsync(silent: true);
        }
        catch (Exception ex)
        {
            TxtDispatchError.Text = $"Failed to dispatch: {ex.Message}";
            TxtDispatchError.IsVisible = true;
        }
    }

    private void BtnApproveLeave_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is Guid leaveId)
        {
            _reviewTargetLeaveId = leaveId;
            var item = _adminLeaves.FirstOrDefault(l => l.Id == leaveId);

            TxtReviewLeaveTitle.Text = "Approve Leave Request";
            TxtReviewLeaveDetails.Text = $"Employee: {item?.UserName} ({item?.TotalDaysText}) — {item?.DateRangeText}";
            TxtReviewLeaveReason.Text = $"Reason: {item?.Reason}";
            TxtReviewSupervisorComments.Text = "Approved.";
            ReviewLeaveModal.IsVisible = true;
        }
    }

    private void BtnRejectLeave_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is Guid leaveId)
        {
            _reviewTargetLeaveId = leaveId;
            var item = _adminLeaves.FirstOrDefault(l => l.Id == leaveId);

            TxtReviewLeaveTitle.Text = "Reject Leave Request";
            TxtReviewLeaveDetails.Text = $"Employee: {item?.UserName} ({item?.TotalDaysText}) — {item?.DateRangeText}";
            TxtReviewLeaveReason.Text = $"Reason: {item?.Reason}";
            TxtReviewSupervisorComments.Text = "";
            ReviewLeaveModal.IsVisible = true;
        }
    }

    private void BtnCancelReviewLeave_Click(object? sender, RoutedEventArgs e)
    {
        ReviewLeaveModal.IsVisible = false;
        _reviewTargetLeaveId = null;
    }

    private async void BtnConfirmApproveLeave_Click(object? sender, RoutedEventArgs e)
    {
        if (!_reviewTargetLeaveId.HasValue) return;

        try
        {
            var comments = TxtReviewSupervisorComments.Text?.Trim();
            await _apiClient.ReviewLeaveAsync(_reviewTargetLeaveId.Value, "APPROVE", comments);
            ReviewLeaveModal.IsVisible = false;
            _reviewTargetLeaveId = null;

            ShowToast("✓ Leave Approved", "Employee application was approved.");
            await LoadAdminLeavesAsync(silent: true);
        }
        catch (Exception ex)
        {
            ShowToast("⚠️ Review Error", ex.Message);
        }
    }

    private async void BtnConfirmRejectLeave_Click(object? sender, RoutedEventArgs e)
    {
        if (!_reviewTargetLeaveId.HasValue) return;

        try
        {
            var comments = TxtReviewSupervisorComments.Text?.Trim();
            await _apiClient.ReviewLeaveAsync(_reviewTargetLeaveId.Value, "REJECT", comments);
            ReviewLeaveModal.IsVisible = false;
            _reviewTargetLeaveId = null;

            ShowToast("✕ Leave Rejected", "Employee application was rejected.");
            await LoadAdminLeavesAsync(silent: true);
        }
        catch (Exception ex)
        {
            ShowToast("⚠️ Review Error", ex.Message);
        }
    }

    private void BtnOpenAddStaffModal_Click(object? sender, RoutedEventArgs e)
    {
        TxtAddStaffFullName.Text = "";
        TxtAddStaffEmail.Text = "";
        TxtAddStaffUsername.Text = "";
        TxtAddStaffPassword.Text = "";
        TxtAddStaffStationId.Text = "";
        TxtAddStaffError.IsVisible = false;
        AddStaffModal.IsVisible = true;
        TxtAddStaffFullName.Focus();
    }

    private void BtnCancelAddStaff_Click(object? sender, RoutedEventArgs e)
    {
        AddStaffModal.IsVisible = false;
    }

    private async void BtnSubmitAddStaff_Click(object? sender, RoutedEventArgs e)
    {
        TxtAddStaffError.IsVisible = false;
        var fullName = TxtAddStaffFullName.Text?.Trim();
        var email = TxtAddStaffEmail.Text?.Trim();
        var password = TxtAddStaffPassword.Text?.Trim();

        if (string.IsNullOrWhiteSpace(fullName) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            TxtAddStaffError.Text = "Full Name, Email and Password are required.";
            TxtAddStaffError.IsVisible = true;
            return;
        }

        var roleItem = CmbAddStaffRole.SelectedItem as ComboBoxItem;
        var role = roleItem?.Tag?.ToString() ?? "EMPLOYEE";

        var workModeItem = CmbAddStaffWorkMode.SelectedItem as ComboBoxItem;
        var workMode = workModeItem?.Tag?.ToString() ?? "IN_OFFICE";

        var username = TxtAddStaffUsername.Text?.Trim();
        var stationId = TxtAddStaffStationId.Text?.Trim();

        try
        {
            var request = new CreateStaffRequest
            {
                FullName = fullName,
                Email = email,
                Username = string.IsNullOrWhiteSpace(username) ? null : username,
                Password = password,
                Role = role,
                WorkMode = workMode,
                StationId = string.IsNullOrWhiteSpace(stationId) ? null : stationId
            };

            await _apiClient.CreateStaffAsync(request);
            AddStaffModal.IsVisible = false;
            ShowToast("👥 Team Member Created", $"{fullName} has been added.");

            await LoadStaffDirectoryAsync(silent: true);
        }
        catch (Exception ex)
        {
            TxtAddStaffError.Text = $"Failed to add staff: {ex.Message}";
            TxtAddStaffError.IsVisible = true;
        }
    }

    private async void BtnExportTimesheetCsv_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            TxtStatusBar.Text = $"Downloading timesheet CSV export ({_timesheetPeriod})...";
            var csvBytes = await _apiClient.ExportTimesheetCsvAsync(period: _timesheetPeriod);

            if (csvBytes != null && csvBytes.Length > 0)
            {
                var desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                var filePath = Path.Combine(desktopDir, $"Punnya_Timesheet_{_timesheetPeriod}_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
                await File.WriteAllBytesAsync(filePath, csvBytes);

                ShowToast("⬇ CSV Exported", $"Saved to Desktop: {Path.GetFileName(filePath)}");
                Process.Start(new ProcessStartInfo
                {
                    FileName = filePath,
                    UseShellExecute = true
                });
            }
            else
            {
                ShowToast("⚠️ Export CSV", $"No timesheet records available for {_timesheetPeriod}.");
            }
        }
        catch (Exception ex)
        {
            ShowToast("⚠️ Export Failed", ex.Message);
        }
    }

    private async void BtnExportAttendanceCsv_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            TxtStatusBar.Text = "Downloading Month-End Attendance CSV report...";
            var now = DateTime.UtcNow;
            var csvBytes = await _apiClient.ExportAttendanceReportCsvAsync(now.Year, now.Month);

            if (csvBytes != null && csvBytes.Length > 0)
            {
                var desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                var filePath = Path.Combine(desktopDir, $"Punnya_Attendance_Report_{now:yyyyMM}_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
                await File.WriteAllBytesAsync(filePath, csvBytes);

                ShowToast("📊 Attendance Report Exported", $"Saved to Desktop: {Path.GetFileName(filePath)}");
                Process.Start(new ProcessStartInfo
                {
                    FileName = filePath,
                    UseShellExecute = true
                });
            }
            else
            {
                ShowToast("⚠️ Export CSV", "No attendance records available for this month.");
            }
        }
        catch (Exception ex)
        {
            ShowToast("⚠️ Export Failed", ex.Message);
        }
    }

    private async void BtnExportPerformanceCsv_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            TxtStatusBar.Text = $"Downloading Staff Performance CSV report ({_timesheetPeriod})...";
            var csvBytes = await _apiClient.ExportPerformanceReportCsvAsync(period: _timesheetPeriod);

            if (csvBytes != null && csvBytes.Length > 0)
            {
                var desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                var filePath = Path.Combine(desktopDir, $"Punnya_Staff_Performance_{_timesheetPeriod}_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
                await File.WriteAllBytesAsync(filePath, csvBytes);

                ShowToast("📈 Performance Report Exported", $"Saved to Desktop: {Path.GetFileName(filePath)}");
                Process.Start(new ProcessStartInfo
                {
                    FileName = filePath,
                    UseShellExecute = true
                });
            }
            else
            {
                ShowToast("⚠️ Export CSV", $"No staff performance records available for {_timesheetPeriod}.");
            }
        }
        catch (Exception ex)
        {
            ShowToast("⚠️ Export Failed", ex.Message);
        }
    }

    private async void BtnExportLeaveReportCsv_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            TxtStatusBar.Text = "Downloading Leave Analytics & Audit CSV report...";
            var csvBytes = await _apiClient.ExportLeaveReportCsvAsync(period: "month", viewType: "summary");

            if (csvBytes != null && csvBytes.Length > 0)
            {
                var desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                var filePath = Path.Combine(desktopDir, $"Punnya_Leave_Report_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
                await File.WriteAllBytesAsync(filePath, csvBytes);

                ShowToast("🏖️ Leave Report Exported", $"Saved to Desktop: {Path.GetFileName(filePath)}");
                Process.Start(new ProcessStartInfo
                {
                    FileName = filePath,
                    UseShellExecute = true
                });
            }
            else
            {
                ShowToast("⚠️ Export CSV", "No leave report records available.");
            }
        }
        catch (Exception ex)
        {
            ShowToast("⚠️ Export Failed", ex.Message);
        }
    }

    private async void BtnOpenBulkImportModal_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            TxtBulkImportCsv.Text = string.Empty;
            _parsedTasks.Clear();
            TxtBulkImportSummary.Text = "Paste or load CSV data above and click 'Parse & Validate'.";
            TxtBulkImportProgress.Text = string.Empty;
            ChkBulkSelectAll.IsChecked = true;
            BulkImportTasksModal.IsVisible = true;

            if (_staffMembers == null || _staffMembers.Count == 0)
            {
                await LoadStaffDirectoryAsync(silent: true);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[BulkImport] Open error: {ex.Message}");
        }
    }

    private void BtnCloseBulkImport_Click(object? sender, RoutedEventArgs e)
    {
        BulkImportTasksModal.IsVisible = false;
    }

    private void BtnBulkImportSampleMatrix_Click(object? sender, RoutedEventArgs e)
    {
        TxtBulkImportCsv.Text = TaskCsvImporter.GetSampleMatrixCsv();
        BtnBulkImportParse_Click();
    }

    private void BtnBulkImportSampleLinear_Click(object? sender, RoutedEventArgs e)
    {
        TxtBulkImportCsv.Text = TaskCsvImporter.GetSampleLinearCsv();
        BtnBulkImportParse_Click();
    }

    private async void BtnBulkImportBrowse_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Open CSV/Excel File for Task Dispatch",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Spreadsheets (*.xlsx, *.csv, *.tsv)") { Patterns = new[] { "*.xlsx", "*.csv", "*.tsv", "*.txt" } },
                    new FilePickerFileType("Excel Workbooks (*.xlsx)") { Patterns = new[] { "*.xlsx" } },
                    new FilePickerFileType("CSV and TSV files") { Patterns = new[] { "*.csv", "*.tsv", "*.txt" } },
                    new FilePickerFileType("All files") { Patterns = new[] { "*.*" } }
                }
            });

            if (files.Count > 0)
            {
                var file = files[0];
                string text = string.Empty;
                var localPath = file.TryGetLocalPath() ?? (file.Path.IsFile ? file.Path.LocalPath : null);

                if (!string.IsNullOrWhiteSpace(localPath) && TaskCsvImporter.IsExcelFile(localPath))
                {
                    try
                    {
                        await using var stream = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        text = TaskCsvImporter.ConvertExcelToCsv(stream);
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[BulkImport] Excel read error: {ex.Message}");
                    }
                }
                else if (!string.IsNullOrWhiteSpace(localPath) && File.Exists(localPath))
                {
                    try
                    {
                        // Open with FileShare.ReadWrite so even if Excel has the CSV open, it won't crash!
                        await using var stream = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        using var reader = new StreamReader(stream);
                        text = await reader.ReadToEndAsync();
                    }
                    catch (IOException)
                    {
                        // Fallback to Avalonia storage provider stream
                        await using var fallbackStream = await file.OpenReadAsync();
                        using var fallbackReader = new StreamReader(fallbackStream);
                        text = await fallbackReader.ReadToEndAsync();
                    }
                }
                else
                {
                    if (file.Name.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
                    {
                        await using var stream = await file.OpenReadAsync();
                        text = TaskCsvImporter.ConvertExcelToCsv(stream);
                    }
                    else
                    {
                        await using var stream = await file.OpenReadAsync();
                        using var reader = new StreamReader(stream);
                        text = await reader.ReadToEndAsync();
                    }
                }

                if (!string.IsNullOrWhiteSpace(text))
                {
                    TxtBulkImportCsv.Text = text;
                    BtnBulkImportParse_Click();
                }
                else
                {
                    ShowToast("⚠️ Empty File", "The selected file contains no text.");
                }
            }
        }
        catch (IOException ioEx)
        {
            Debug.WriteLine($"[BulkImport] File in use: {ioEx.Message}");
            ShowToast("⚠️ File In Use", "The CSV file is currently open in Excel or another program. Please close Excel or paste the CSV text directly.");
            TxtBulkImportSummary.Text = "⚠️ The file is in use by another program (e.g. Excel). Close Excel or paste the CSV text directly.";
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[BulkImport] Error opening file: {ex.Message}");
            ShowToast("⚠️ Error Opening File", ex.Message);
            TxtBulkImportSummary.Text = $"⚠️ Error opening file: {ex.Message}";
        }
    }

    private void BtnBulkImportParse_Click(object? sender = null, RoutedEventArgs? e = null)
    {
        try
        {
            var text = TxtBulkImportCsv.Text?.Trim();
            if (string.IsNullOrWhiteSpace(text))
            {
                TxtBulkImportSummary.Text = "Please enter or paste CSV text first.";
                return;
            }

            var result = TaskCsvImporter.Parse(text, _staffMembers);
            _parsedTasks.Clear();
            foreach (var t in result.Tasks)
            {
                _parsedTasks.Add(t);
            }

            TxtBulkImportSummary.Text = $"Parsed {result.TotalFound} tasks ({result.DetectedFormatLabel}) • {result.MatchedStaffCount} staff matched • {result.UnassignedCount} unassigned";
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[BulkImport] Parse error: {ex.Message}");
            ShowToast("⚠️ Parse Error", $"Failed to parse CSV: {ex.Message}");
            TxtBulkImportSummary.Text = $"⚠️ Error parsing CSV: {ex.Message}";
        }
    }

    private void ChkBulkSelectAll_CheckedChanged(object? sender, RoutedEventArgs e)
    {
        var isChecked = ChkBulkSelectAll.IsChecked == true;
        foreach (var t in _parsedTasks)
        {
            t.IsSelected = isChecked;
        }
    }

    private async void BtnSubmitBulkImport_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var selected = _parsedTasks.Where(t => t.IsSelected && !string.IsNullOrWhiteSpace(t.Title)).ToList();
            if (selected.Count == 0)
            {
                TxtBulkImportProgress.Text = "⚠️ No tasks selected for import.";
                return;
            }

            BtnSubmitBulkImport.IsEnabled = false;
            int successCount = 0;
            int failCount = 0;

            for (int i = 0; i < selected.Count; i++)
            {
                var item = selected[i];
                TxtBulkImportProgress.Text = $"Dispatching task {i + 1} of {selected.Count}: {item.Title}...";

                try
                {
                    DateTime? dueDateUtc = item.DueDate.HasValue
                        ? DateTime.SpecifyKind(item.DueDate.Value, DateTimeKind.Utc)
                        : null;

                    await _apiClient.CreateTaskAsync(new CreateTaskRequest
                    {
                        Title = item.Title,
                        Description = item.Description,
                        Priority = item.Priority,
                        AssignedTo = item.AssignedTo,
                        DeliverableRequired = item.DeliverableRequired,
                        DueDate = dueDateUtc
                    });
                    successCount++;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[BulkImport] Error creating task: {ex.Message}");
                    failCount++;
                }
            }

            BulkImportTasksModal.IsVisible = false;
            ShowToast("🚀 Bulk Tasks Dispatched", $"Successfully dispatched {successCount} tasks ({failCount} failed).");

            await LoadAllAdminTasksAsync(silent: true);
            await LoadAssignedTasksAsync(silent: true);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[BulkImport] Dispatch error: {ex.Message}");
            ShowToast("⚠️ Dispatch Error", ex.Message);
            TxtBulkImportProgress.Text = $"⚠️ Error: {ex.Message}";
        }
        finally
        {
            BtnSubmitBulkImport.IsEnabled = true;
        }
    }

    private void BtnEditStaff_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is Guid staffId)
        {
            var member = _staffMembers.FirstOrDefault(s => s.Id == staffId);
            if (member == null) return;

            _editStaffTargetId = staffId;
            TxtEditStaffFullName.Text = member.FullName;
            TxtEditStaffEmail.Text = member.Email;
            TxtEditStaffUsername.Text = member.Username ?? string.Empty;
            TxtEditStaffStationId.Text = member.StationId ?? string.Empty;
            TxtEditStaffPassword.Text = string.Empty;
            SetPasswordMask(TxtEditStaffPassword, BtnToggleEditStaffPassword, masked: true);
            ChkEditStaffIsActive.IsChecked = member.IsActive;
            TxtEditStaffError.IsVisible = false;

            for (int i = 0; i < CmbEditStaffRole.Items.Count; i++)
            {
                if (CmbEditStaffRole.Items[i] is ComboBoxItem item && (string.Equals(item.Tag?.ToString(), member.Role, StringComparison.OrdinalIgnoreCase) || (string.Equals(item.Tag?.ToString(), "MONITOR", StringComparison.OrdinalIgnoreCase) && string.Equals(member.Role, "VIEWER", StringComparison.OrdinalIgnoreCase))))
                {
                    CmbEditStaffRole.SelectedIndex = i;
                    break;
                }
            }

            for (int i = 0; i < CmbEditStaffWorkMode.Items.Count; i++)
            {
                if (CmbEditStaffWorkMode.Items[i] is ComboBoxItem item && string.Equals(item.Tag?.ToString(), member.WorkMode, StringComparison.OrdinalIgnoreCase))
                {
                    CmbEditStaffWorkMode.SelectedIndex = i;
                    break;
                }
            }

            EditStaffModal.IsVisible = true;
            TxtEditStaffFullName.Focus();
        }
    }

    private void BtnCancelEditStaff_Click(object? sender, RoutedEventArgs e)
    {
        TxtEditStaffPassword.Text = string.Empty;
        EditStaffModal.IsVisible = false;
        _editStaffTargetId = null;
    }

    private async void BtnSubmitEditStaff_Click(object? sender, RoutedEventArgs e)
    {
        if (!_editStaffTargetId.HasValue) return;

        TxtEditStaffError.IsVisible = false;
        var fullName = TxtEditStaffFullName.Text?.Trim();
        var email = TxtEditStaffEmail.Text?.Trim();

        if (string.IsNullOrWhiteSpace(fullName) || string.IsNullOrWhiteSpace(email))
        {
            TxtEditStaffError.Text = "Full Name and Email are required.";
            TxtEditStaffError.IsVisible = true;
            return;
        }

        var roleItem = CmbEditStaffRole.SelectedItem as ComboBoxItem;
        var role = roleItem?.Tag?.ToString() ?? "EMPLOYEE";

        var workModeItem = CmbEditStaffWorkMode.SelectedItem as ComboBoxItem;
        var workMode = workModeItem?.Tag?.ToString() ?? "IN_OFFICE";

        var username = TxtEditStaffUsername.Text?.Trim();
        var stationId = TxtEditStaffStationId.Text?.Trim();
        var isActive = ChkEditStaffIsActive.IsChecked == true;
        var newPassword = TxtEditStaffPassword.Text?.Trim();

        try
        {
            await _apiClient.UpdateStaffAsync(_editStaffTargetId.Value, new UpdateStaffRequest
            {
                FullName = fullName,
                Email = email,
                Username = string.IsNullOrWhiteSpace(username) ? null : username,
                Role = role,
                WorkMode = workMode,
                StationId = string.IsNullOrWhiteSpace(stationId) ? null : stationId,
                IsActive = isActive,
                NewPassword = string.IsNullOrWhiteSpace(newPassword) ? null : newPassword
            });

            var updatedStaffId = _editStaffTargetId.Value;
            TxtEditStaffPassword.Text = string.Empty;
            EditStaffModal.IsVisible = false;
            _editStaffTargetId = null;
            if (!string.IsNullOrWhiteSpace(newPassword) && _currentUser?.Id == updatedStaffId)
            {
                var (savedUser, _, remember) = CredentialStorage.LoadCredentials();
                SyncLocalWorkstationPassword(_currentUser.Email, newPassword, remember && !string.IsNullOrWhiteSpace(savedUser));
            }
            ShowToast("✓ Profile Updated", $"{fullName}'s profile was updated.");
            await LoadStaffDirectoryAsync(silent: true);
        }
        catch (Exception ex)
        {
            TxtEditStaffError.Text = $"Update failed: {ex.Message}";
            TxtEditStaffError.IsVisible = true;
        }
    }

    private void BtnResetStaffPassword_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is Guid staffId)
        {
            var member = _staffMembers.FirstOrDefault(s => s.Id == staffId);
            if (member == null) return;

            _resetPasswordTargetId = staffId;
            TxtResetPasswordTargetInfo.Text = $"Target: {member.FullName} ({member.Email})";
            TxtResetPasswordNewPassword.Text = string.Empty;
            SetPasswordMask(TxtResetPasswordNewPassword, BtnToggleAdminResetPassword, masked: false);
            TxtResetPasswordError.IsVisible = false;
            ResetStaffPasswordModal.IsVisible = true;
            TxtResetPasswordNewPassword.Focus();
        }
    }

    private void BtnCancelResetPassword_Click(object? sender, RoutedEventArgs e)
    {
        ResetStaffPasswordModal.IsVisible = false;
        _resetPasswordTargetId = null;
    }

    private async void BtnSubmitResetPassword_Click(object? sender, RoutedEventArgs e)
    {
        if (!_resetPasswordTargetId.HasValue) return;

        TxtResetPasswordError.IsVisible = false;
        var newPassword = TxtResetPasswordNewPassword.Text?.Trim();

        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 4)
        {
            TxtResetPasswordError.Text = "Please enter a valid password (minimum 4 characters).";
            TxtResetPasswordError.IsVisible = true;
            return;
        }

        try
        {
            var targetId = _resetPasswordTargetId.Value;
            await _apiClient.ResetStaffPasswordAsync(targetId, newPassword);
            ResetStaffPasswordModal.IsVisible = false;
            _resetPasswordTargetId = null;
            if (_currentUser?.Id == targetId)
            {
                var (savedUser, _, remember) = CredentialStorage.LoadCredentials();
                SyncLocalWorkstationPassword(_currentUser.Email, newPassword, remember && !string.IsNullOrWhiteSpace(savedUser));
            }
            ShowToast("🔑 Password Reset", "New temporary credentials saved.");
        }
        catch (Exception ex)
        {
            TxtResetPasswordError.Text = $"Reset failed: {ex.Message}";
            TxtResetPasswordError.IsVisible = true;
        }
    }

    private async void BtnToggleStaffStatus_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is Guid staffId)
        {
            try
            {
                var ok = await _apiClient.ToggleStaffStatusAsync(staffId);
                if (ok)
                {
                    ShowToast("Staff Status Changed", "Staff account status toggled.");
                    await LoadStaffDirectoryAsync(silent: true);
                }
            }
            catch (Exception ex)
            {
                ShowToast("⚠️ Status Change Failed", ex.Message);
            }
        }
    }

    private async void BtnDeleteStaff_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is Guid staffId)
        {
            var member = _staffMembers.FirstOrDefault(s => s.Id == staffId);
            var name = member?.FullName ?? "staff member";

            if (_currentUser != null && staffId == _currentUser.Id)
            {
                ShowToast("⚠️ Action Blocked", "You cannot delete your own active administrator account.");
                return;
            }

            try
            {
                var ok = await _apiClient.DeleteStaffAsync(staffId);
                if (ok)
                {
                    ShowToast("🗑 Staff Deleted", $"{name} was removed from the workforce directory.");
                    await LoadStaffDirectoryAsync(silent: true);
                    await LoadAllAdminTasksAsync(silent: true);
                }
                else
                {
                    ShowToast("⚠️ Delete Failed", "Could not remove staff member.");
                }
            }
            catch (Exception ex)
            {
                ShowToast("⚠️ Delete Failed", ex.Message);
            }
        }
    }

    private async void BtnRefreshWorkforce_Click(object? sender, RoutedEventArgs e) => await LoadWorkforceFleetAsync();
    private async void BtnRefreshAllTasks_Click(object? sender, RoutedEventArgs e) => await LoadAllAdminTasksAsync();
    private async void BtnRefreshTimesheet_Click(object? sender, RoutedEventArgs e) => await LoadTimesheetSummaryAsync();
    private async void BtnRefreshAdminLeaves_Click(object? sender, RoutedEventArgs e) => await LoadAdminLeavesAsync();
    private async void BtnRefreshStaff_Click(object? sender, RoutedEventArgs e) => await LoadStaffDirectoryAsync();

    #endregion

    #region Leave Center (Personal)

    private async void BtnOpenLeaveCenter_Click(object? sender, RoutedEventArgs e)
    {
        TxtLeaveStartDate.Text = DateTime.UtcNow.ToString("yyyy-MM-dd");
        TxtLeaveEndDate.Text = DateTime.UtcNow.AddDays(1).ToString("yyyy-MM-dd");
        TxtLeaveReason.Text = "";
        TxtLeaveFormMessage.IsVisible = false;

        LeaveCenterModal.IsVisible = true;
        await LoadLeaveHistoryAsync();
    }

    private void BtnCloseLeaveCenter_Click(object? sender, RoutedEventArgs e)
    {
        LeaveCenterModal.IsVisible = false;
    }

    private async void BtnRefreshLeaves_Click(object? sender, RoutedEventArgs e)
    {
        await LoadLeaveHistoryAsync();
    }

    private async Task LoadLeaveHistoryAsync()
    {
        try
        {
            var leaves = await _apiClient.GetMyLeavesAsync();
            _leaves.Clear();
            foreach (var l in leaves)
            {
                _leaves.Add(new LeaveItemViewModel(l));
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Leaves] Load error: {ex.Message}");
        }
    }

    private async void BtnSubmitLeaveApplication_Click(object? sender, RoutedEventArgs e)
    {
        TxtLeaveFormMessage.IsVisible = false;

        var leaveTypeItem = CmbLeaveType.SelectedItem as ComboBoxItem;
        var leaveType = leaveTypeItem?.Tag?.ToString() ?? "CASUAL";
        var startStr = TxtLeaveStartDate.Text?.Trim() ?? "";
        var endStr = TxtLeaveEndDate.Text?.Trim() ?? "";
        var reason = TxtLeaveReason.Text?.Trim() ?? "";

        if (!DateTime.TryParse(startStr, out var startDate) || !DateTime.TryParse(endStr, out var endDate))
        {
            TxtLeaveFormMessage.Text = "Please enter valid dates (YYYY-MM-DD).";
            TxtLeaveFormMessage.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
            TxtLeaveFormMessage.IsVisible = true;
            return;
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            TxtLeaveFormMessage.Text = "Please provide a reason or justification.";
            TxtLeaveFormMessage.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
            TxtLeaveFormMessage.IsVisible = true;
            return;
        }

        try
        {
            var request = new CreateLeaveRequestDto
            {
                LeaveType = leaveType,
                StartDate = startDate,
                EndDate = endDate,
                Reason = reason
            };

            await _apiClient.ApplyLeaveAsync(request);

            TxtLeaveFormMessage.Text = "✓ Application submitted for supervisor review!";
            TxtLeaveFormMessage.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
            TxtLeaveFormMessage.IsVisible = true;
            TxtLeaveReason.Text = "";

            await LoadLeaveHistoryAsync();
        }
        catch (Exception ex)
        {
            TxtLeaveFormMessage.Text = $"Submission failed: {ex.Message}";
            TxtLeaveFormMessage.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
            TxtLeaveFormMessage.IsVisible = true;
        }
    }

    #endregion

    #region Executive Reports & Audits

    private async void BtnReportSubTab_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string subTab)
        {
            _reportSubTab = subTab;
            UpdateReportSubTabStyles();
            await LoadActiveReportAsync();
        }
    }

    private void UpdateReportSubTabStyles()
    {
        SetFilterButtonStyle(BtnRepSubAttendance, _reportSubTab == "attendance");
        SetFilterButtonStyle(BtnRepSubPerformance, _reportSubTab == "performance");
        SetFilterButtonStyle(BtnRepSubLeaves, _reportSubTab == "leaves");

        PanelRepAttendanceFilters.IsVisible = _reportSubTab == "attendance";
        PanelRepPerformanceFilters.IsVisible = _reportSubTab == "performance";
        PanelRepLeavesFilters.IsVisible = _reportSubTab == "leaves";

        GridRepAttendanceSummary.IsVisible = _reportSubTab == "attendance" && !_isDailyLogView;
        GridRepAttendanceDailyLog.IsVisible = _reportSubTab == "attendance" && _isDailyLogView;
        GridRepPerformance.IsVisible = _reportSubTab == "performance";
        GridRepLeaves.IsVisible = _reportSubTab == "leaves";
    }

    private async void CmbRepAttendanceMonth_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (CmbRepAttendanceMonth == null) return;
        var selectedItem = CmbRepAttendanceMonth.SelectedItem as ComboBoxItem;
        if (selectedItem?.Tag != null && int.TryParse(selectedItem.Tag.ToString(), out int m))
        {
            _reportAttendanceMonth = m;
        }
        else
        {
            _reportAttendanceMonth = CmbRepAttendanceMonth.SelectedIndex + 1;
        }

        if (_currentUser != null && _reportSubTab == "attendance")
        {
            await LoadActiveReportAsync();
        }
    }

    private async void CmbRepAttendanceYear_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (CmbRepAttendanceYear == null) return;
        var selectedItem = CmbRepAttendanceYear.SelectedItem as ComboBoxItem;
        var tagOrContent = selectedItem?.Tag?.ToString() ?? selectedItem?.Content?.ToString();
        if (int.TryParse(tagOrContent, out int y))
        {
            _reportAttendanceYear = y;
        }

        if (_currentUser != null && _reportSubTab == "attendance")
        {
            await LoadActiveReportAsync();
        }
    }

    private void BtnRepToggleAttendanceMode_Click(object? sender, RoutedEventArgs e)
    {
        _isDailyLogView = !_isDailyLogView;
        GridRepAttendanceSummary.IsVisible = !_isDailyLogView;
        GridRepAttendanceDailyLog.IsVisible = _isDailyLogView;
        BtnRepToggleAttendanceMode.Content = _isDailyLogView ? "Switch to Monthly Summary" : "Switch to Daily Logs";
    }

    private async void BtnRepPerfPeriod_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string period)
        {
            _reportPerfPeriod = period;
            SetFilterButtonStyle(BtnRepPerfToday, period == "today");
            SetFilterButtonStyle(BtnRepPerfWeek, period == "week");
            SetFilterButtonStyle(BtnRepPerfMonth, period == "month");
            SetFilterButtonStyle(BtnRepPerfLastMonth, period == "last_month");
            SetFilterButtonStyle(BtnRepPerfYear, period == "year");

            await LoadActiveReportAsync();
        }
    }

    private async void BtnRepLeavePeriod_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string period)
        {
            _reportLeavePeriod = period;
            SetFilterButtonStyle(BtnRepLeaveMonth, period == "month");
            SetFilterButtonStyle(BtnRepLeaveLastMonth, period == "last_month");
            SetFilterButtonStyle(BtnRepLeaveYear, period == "year");

            await LoadActiveReportAsync();
        }
    }

    private void TxtRepSearch_TextChanged(object? sender, TextChangedEventArgs e)
    {
        FilterReportsView();
    }

    private async void BtnRefreshActiveReport_Click(object? sender, RoutedEventArgs e)
    {
        await LoadActiveReportAsync();
    }

    private async void BtnExportActiveReportCsv_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            Guid? targetEmpId = IsAdminOrManager ? null : _currentUser?.Id;
            byte[]? csvBytes = null;
            string fileName = "";

            if (_reportSubTab == "attendance")
            {
                TxtStatusBar.Text = $"Exporting attendance CSV ({_reportAttendanceYear}-{_reportAttendanceMonth:D2})...";
                csvBytes = await _apiClient.ExportAttendanceReportCsvAsync(_reportAttendanceYear, _reportAttendanceMonth, targetEmpId);
                fileName = $"Punnya_Attendance_{_reportAttendanceYear}_{_reportAttendanceMonth:D2}_{DateTime.Now:yyyyMMdd_HHmmss}.csv";
            }
            else if (_reportSubTab == "performance")
            {
                TxtStatusBar.Text = $"Exporting staff performance CSV ({_reportPerfPeriod})...";
                csvBytes = await _apiClient.ExportPerformanceReportCsvAsync(period: _reportPerfPeriod, employeeId: targetEmpId);
                fileName = $"Punnya_Performance_{_reportPerfPeriod}_{DateTime.Now:yyyyMMdd_HHmmss}.csv";
            }
            else if (_reportSubTab == "leaves")
            {
                TxtStatusBar.Text = $"Exporting leave audits CSV ({_reportLeavePeriod})...";
                csvBytes = await _apiClient.ExportLeaveReportCsvAsync(period: _reportLeavePeriod, viewType: "summary", employeeId: targetEmpId);
                fileName = $"Punnya_Leaves_{_reportLeavePeriod}_{DateTime.Now:yyyyMMdd_HHmmss}.csv";
            }

            if (csvBytes != null && csvBytes.Length > 0)
            {
                var desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                var filePath = Path.Combine(desktopDir, fileName);
                await File.WriteAllBytesAsync(filePath, csvBytes);

                ShowToast("📊 Report CSV Exported", $"Saved to Desktop: {fileName}");
                Process.Start(new ProcessStartInfo
                {
                    FileName = filePath,
                    UseShellExecute = true
                });
            }
            else
            {
                ShowToast("⚠️ Export CSV", "No report records available to export.");
            }
        }
        catch (Exception ex)
        {
            ShowToast("⚠️ Export Failed", ex.Message);
        }
    }

    private async Task LoadActiveReportAsync(bool silent = false)
    {
        if (_currentUser == null) return;

        try
        {
            if (!silent)
            {
                TxtStatusBar.Text = "Loading enterprise report data...";
            }

            Guid? targetEmpId = IsAdminOrManager ? null : _currentUser.Id;

            if (_reportSubTab == "attendance")
            {
                var report = await _apiClient.GetAttendanceReportAsync(
                    year: _reportAttendanceYear,
                    month: _reportAttendanceMonth,
                    employeeId: targetEmpId);

                _lastAttendanceReport = report;

                if (report != null)
                {
                    TxtRepCard1Title.Text = "WORKING DAYS";
                    TxtRepCard1Value.Text = report.TotalWorkingDays.ToString();
                    TxtRepCard2Title.Text = "ELAPSED DAYS";
                    TxtRepCard2Value.Text = report.WorkingDaysElapsed.ToString();
                    TxtRepCard3Title.Text = "ATTENDANCE RATE";
                    TxtRepCard3Value.Text = $"{report.AverageAttendanceRate:F1}%";
                    TxtRepCard4Title.Text = "HOURS LOGGED";
                    TxtRepCard4Value.Text = $"{report.TotalHoursLogged:F1}h";
                }

                FilterReportsView();
            }
            else if (_reportSubTab == "performance")
            {
                var report = await _apiClient.GetPerformanceReportAsync(
                    period: _reportPerfPeriod,
                    employeeId: targetEmpId);

                _lastPerformanceReport = report;

                if (report != null)
                {
                    TxtRepCard1Title.Text = "TASKS ASSIGNED";
                    TxtRepCard1Value.Text = report.TotalTasksAssigned.ToString();
                    TxtRepCard2Title.Text = "TASKS COMPLETED";
                    TxtRepCard2Value.Text = report.TotalTasksCompleted.ToString();
                    TxtRepCard3Title.Text = "COMPLETION RATE";
                    TxtRepCard3Value.Text = $"{report.TeamCompletionRate:F1}%";
                    TxtRepCard4Title.Text = "AVG FOCUS SCORE";
                    TxtRepCard4Value.Text = $"{report.AverageFocusScore:F1}%";
                }

                FilterReportsView();
            }
            else if (_reportSubTab == "leaves")
            {
                var report = await _apiClient.GetLeaveReportAsync(
                    period: _reportLeavePeriod,
                    employeeId: targetEmpId);

                _lastLeaveReport = report;

                if (report != null)
                {
                    TxtRepCard1Title.Text = "TOTAL REQUESTS";
                    TxtRepCard1Value.Text = report.TotalApplications.ToString();
                    TxtRepCard2Title.Text = "APPROVED DAYS";
                    TxtRepCard2Value.Text = report.TotalApprovedDays.ToString();
                    TxtRepCard3Title.Text = "PENDING REQUESTS";
                    TxtRepCard3Value.Text = report.TotalPendingRequests.ToString();
                    TxtRepCard4Title.Text = "REJECTED REQUESTS";
                    TxtRepCard4Value.Text = report.TotalRejectedRequests.ToString();
                }

                FilterReportsView();
            }

            if (!silent)
            {
                TxtStatusBar.Text = "Reports up to date.";
            }
        }
        catch (Exception ex)
        {
            TxtStatusBar.Text = $"Failed to load report: {ex.Message}";
        }
    }

    private void FilterReportsView()
    {
        var q = TxtRepSearch?.Text?.Trim().ToLowerInvariant() ?? "";

        if (_reportSubTab == "attendance")
        {
            _attendanceSummaries.Clear();
            if (_lastAttendanceReport?.StaffSummaries != null)
            {
                foreach (var s in _lastAttendanceReport.StaffSummaries)
                {
                    if (string.IsNullOrEmpty(q) ||
                        s.EmployeeName.ToLowerInvariant().Contains(q) ||
                        s.Email.ToLowerInvariant().Contains(q) ||
                        (s.StationId != null && s.StationId.ToLowerInvariant().Contains(q)))
                    {
                        _attendanceSummaries.Add(new AdminAttendanceSummaryViewModel(s));
                    }
                }
            }

            _attendanceDailyLogs.Clear();
            if (_lastAttendanceReport?.DailyAttendanceLogs != null)
            {
                foreach (var l in _lastAttendanceReport.DailyAttendanceLogs)
                {
                    if (string.IsNullOrEmpty(q) ||
                        l.EmployeeName.ToLowerInvariant().Contains(q) ||
                        l.Email.ToLowerInvariant().Contains(q) ||
                        l.Date.ToLowerInvariant().Contains(q) ||
                        l.Status.ToLowerInvariant().Contains(q) ||
                        (l.StationId != null && l.StationId.ToLowerInvariant().Contains(q)))
                    {
                        _attendanceDailyLogs.Add(new AdminAttendanceDailyLogViewModel(l));
                    }
                }
            }
        }
        else if (_reportSubTab == "performance")
        {
            _staffPerformances.Clear();
            if (_lastPerformanceReport?.StaffPerformance != null)
            {
                foreach (var p in _lastPerformanceReport.StaffPerformance)
                {
                    if (string.IsNullOrEmpty(q) ||
                        p.EmployeeName.ToLowerInvariant().Contains(q) ||
                        p.Email.ToLowerInvariant().Contains(q) ||
                        p.Role.ToLowerInvariant().Contains(q) ||
                        p.PerformanceRating.ToLowerInvariant().Contains(q) ||
                        (p.StationId != null && p.StationId.ToLowerInvariant().Contains(q)))
                    {
                        _staffPerformances.Add(new AdminStaffPerformanceRowViewModel(p));
                    }
                }
            }
        }
        else if (_reportSubTab == "leaves")
        {
            _leaveSummaries.Clear();
            if (_lastLeaveReport?.StaffSummaries != null)
            {
                foreach (var lv in _lastLeaveReport.StaffSummaries)
                {
                    if (string.IsNullOrEmpty(q) ||
                        lv.EmployeeName.ToLowerInvariant().Contains(q) ||
                        lv.Email.ToLowerInvariant().Contains(q) ||
                        (lv.StationId != null && lv.StationId.ToLowerInvariant().Contains(q)))
                    {
                        _leaveSummaries.Add(new AdminLeaveStaffSummaryViewModel(lv));
                    }
                }
            }
        }
    }

    private static void SetFilterButtonStyle(Button btn, bool isActive)
    {
        btn.Classes.Clear();
        btn.Classes.Add(isActive ? "primary" : "glass");
    }

    #endregion

    #region Standard Desktop Actions & Lifecycle

    private async void BtnRefresh_Click(object? sender, RoutedEventArgs e)
    {
        await LoadAssignedTasksAsync();
    }

    private async void BtnSyncNow_Click(object? sender, RoutedEventArgs e)
    {
        TxtSyncInfo.Text = "Syncing now...";
        await _syncWorker.SyncPendingBatchAsync();
    }

    private void ShowToast(string title, string message)
    {
        TxtToastTitle.Text = title;
        TxtToastMessage.Text = message;
        NotificationToast.IsVisible = true;

        _toastDismissTimer?.Stop();
        _toastDismissTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _toastDismissTimer.Tick += (_, _) =>
        {
            NotificationToast.IsVisible = false;
            _toastDismissTimer.Stop();
        };
        _toastDismissTimer.Start();
    }

    private void BtnDismissToast_Click(object? sender, RoutedEventArgs e)
    {
        NotificationToast.IsVisible = false;
        _toastDismissTimer?.Stop();
    }

    private async void BtnLogout_Click(object? sender, RoutedEventArgs e)
    {
        if (TxtShiftState.Text == "Clocked In" || _shiftStartTime.HasValue)
        {
            try
            {
                await _syncWorker.SyncPendingBatchAsync();
                await _apiClient.ClockOutAsync(_stationId);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Logout] Clock-out on logout error: {ex.Message}");
            }
        }

        StopShiftClock();
        _autoRefreshTimer?.Stop();
        _engine.Stop();
        _syncWorker.Stop();
        _apiClient.Logout();
        _currentUser = null;
        _currentSessionPassword = null;
        MyPasswordModal.IsVisible = false;
        _tasks.Clear();
        _leaves.Clear();
        _workforce.Clear();
        _allTasks.Clear();
        _timesheets.Clear();
        _adminLeaves.Clear();
        _allStaff.Clear();
        _attendanceSummaries.Clear();
        _attendanceDailyLogs.Clear();
        _staffPerformances.Clear();
        _leaveSummaries.Clear();
        _lastAttendanceReport = null;
        _lastPerformanceReport = null;
        _lastLeaveReport = null;

        AdminNavBarBorder.IsVisible = false;
        RoleBadgeBorder.IsVisible = false;
        ViewMyDesk.IsVisible = true;
        ViewWorkforce.IsVisible = false;
        ViewTaskDispatch.IsVisible = false;
        ViewTimesheets.IsVisible = false;
        ViewLeaveApprovals.IsVisible = false;
        ViewStaffDirectory.IsVisible = false;
        ViewReports.IsVisible = false;

        // Reload remembered credentials into textboxes
        SetPasswordMask(TxtLoginPassword, BtnToggleLoginPassword, masked: true, "👁 Show", "🙈 Hide");
        var (savedUser, savedPass, remember) = CredentialStorage.LoadCredentials();
        if (remember && !string.IsNullOrEmpty(savedUser))
        {
            TxtLoginEmail.Text = savedUser;
            TxtLoginPassword.Text = savedPass;
            ChkRememberCredentials.IsChecked = true;
        }
        else
        {
            TxtLoginEmail.Text = string.Empty;
            TxtLoginPassword.Text = string.Empty;
            ChkRememberCredentials.IsChecked = true;
        }

        LoginModal.IsVisible = true;
    }

    private bool _isShuttingDown = false;

    private void MainWindow_Closing(object? sender, WindowClosingEventArgs e)
    {
        PerformFullAppShutdown();
    }

    private void PerformFullAppShutdown()
    {
        if (_isShuttingDown) return;
        _isShuttingDown = true;

        try
        {
            // 1. Auto clock-out if currently clocked in upon app close, PC shutdown, or restart
            if (TxtShiftState.Text == "Clocked In" || _shiftStartTime.HasValue)
            {
                try
                {
                    var syncTask = _syncWorker.SyncPendingBatchAsync();
                    syncTask.Wait(TimeSpan.FromSeconds(2));
                }
                catch { }

                try
                {
                    var clockOutTask = _apiClient.ClockOutAsync(_stationId);
                    clockOutTask.Wait(TimeSpan.FromSeconds(3));
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[Shutdown] Clock-out on exit error: {ex.Message}");
                }
            }

            StopShiftClock();
            _autoRefreshTimer?.Stop();
            _toastDismissTimer?.Stop();

            try { _engine.Stop(); } catch { }
            try { _engine.Dispose(); } catch { }
            try { _syncWorker.Stop(); } catch { }
            try { _syncWorker.Dispose(); } catch { }

            // Fire-and-forget realtime stop so it never hangs or deadlocks
            Task.Run(async () =>
            {
                try { await _realtimeClient.StopAsync(); } catch { }
            });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Shutdown] Error: {ex.Message}");
        }
        finally
        {
            try
            {
                if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                {
                    desktop.Shutdown(0);
                }
            }
            catch { }

        // Force kill the process completely so it never lingers in Task Manager
            Environment.Exit(0);
        }
    }

    #endregion

    #region In-App Auto Update & Self-Patcher

    private void OnHeartbeatUpdatePushReceived(string? latestVersion, bool isExplicitPush)
    {
        if (!isExplicitPush && (string.IsNullOrWhiteSpace(latestVersion) || !IsNewerVersion(latestVersion, CurrentAppVersion)))
        {
            return;
        }

        Dispatcher.UIThread.Post(async () =>
        {
            await CheckForAppUpdatesAsync(showNoUpdateToast: false, forceShow: isExplicitPush);
        });
    }

    private async Task CheckForAppUpdatesAsync(bool showNoUpdateToast = false, bool forceShow = false)
    {
        if (_isCheckingForUpdates || _isDownloadingUpdate) return;
        _isCheckingForUpdates = true;

        try
        {
            var versionInfo = await _apiClient.CheckForUpdateAsync();
            if (versionInfo == null || string.IsNullOrWhiteSpace(versionInfo.LatestVersion))
            {
                if (showNoUpdateToast) ShowToast("App Up to Date", $"Running version {CurrentAppVersion}");
                return;
            }

            if (IsNewerVersion(versionInfo.LatestVersion, CurrentAppVersion))
            {
                if (!forceShow && !showNoUpdateToast && _updateDismissedUntilUtc.HasValue && DateTime.UtcNow < _updateDismissedUntilUtc.Value)
                {
                    return;
                }

                _availableUpdate = versionInfo;
                TxtAppUpdateVersion.Text = $"Version {versionInfo.LatestVersion} is ready to install (Current: v{CurrentAppVersion})";
                if (!string.IsNullOrWhiteSpace(versionInfo.ReleaseNotes))
                {
                    TxtAppUpdateNotes.Text = versionInfo.ReleaseNotes;
                }

                // Reset progress bar & restore button interactivity
                PnlUpdateProgress.IsVisible = false;
                BtnPerformUpdate.IsEnabled = true;
                BtnDismissUpdate.IsEnabled = true;

                // Make sure window is visible, restored, activated and FORCIBLY brought to foreground
                if (WindowState == WindowState.Minimized)
                {
                    WindowState = WindowState.Normal;
                }
                Topmost = false;
                Topmost = true;
                Show();
                Activate();
                Focus();

                // Open prominent update dialog
                AppUpdateModal.IsVisible = true;

                ShowToast("🚀 New Update Available!", $"Version {versionInfo.LatestVersion} is ready to install.");
            }
            else if (showNoUpdateToast)
            {
                ShowToast("App Up to Date", $"You are running the latest version {CurrentAppVersion}.");
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[UpdateCheck] Error: {ex.Message}");
            if (showNoUpdateToast)
            {
                ShowToast("Update Check Error", "Could not check for updates. Please verify your connection.");
            }
        }
        finally
        {
            _isCheckingForUpdates = false;
        }
    }

    private async void BtnCheckUpdates_Click(object? sender, RoutedEventArgs e)
    {
        await CheckForAppUpdatesAsync(showNoUpdateToast: true);
    }

    private async void BtnAdminBroadcastUpdate_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            BtnAdminBroadcastUpdate.IsEnabled = false;
            var (success, message, statusCode) = await _apiClient.BroadcastUpdateAsync();
            if (success)
            {
                ShowToast("📢 Broadcast Dispatched", message);
            }
            else
            {
                ShowToast("Broadcast Failed", message);
            }
        }
        catch (Exception ex)
        {
            ShowToast("Error", ex.Message);
        }
        finally
        {
            BtnAdminBroadcastUpdate.IsEnabled = true;
        }
    }

    private static bool IsNewerVersion(string latest, string current)
    {
        try
        {
            var cleanLatest = latest.Split('-')[0].TrimStart('v', 'V');
            var cleanCurrent = current.Split('-')[0].TrimStart('v', 'V');
            if (Version.TryParse(cleanLatest, out var vLatest) && Version.TryParse(cleanCurrent, out var vCurrent))
            {
                var normLatest = new Version(vLatest.Major, Math.Max(0, vLatest.Minor), Math.Max(0, vLatest.Build), Math.Max(0, vLatest.Revision));
                var normCurrent = new Version(vCurrent.Major, Math.Max(0, vCurrent.Minor), Math.Max(0, vCurrent.Build), Math.Max(0, vCurrent.Revision));
                return normLatest > normCurrent;
            }
        }
        catch { }
        return string.Compare(latest, current, StringComparison.OrdinalIgnoreCase) > 0;
    }

    private void BtnDismissUpdateModal_Click(object? sender, RoutedEventArgs e)
    {
        AppUpdateModal.IsVisible = false;
        Topmost = false;
        _updateDismissedUntilUtc = DateTime.UtcNow.AddMinutes(30);
    }

    private async void BtnPerformUpdate_Click(object? sender, RoutedEventArgs e)
    {
        Topmost = false;
        if (_availableUpdate == null || _isDownloadingUpdate) return;

        _isDownloadingUpdate = true;
        BtnPerformUpdate.IsEnabled = false;
        BtnDismissUpdate.IsEnabled = false;
        PnlUpdateProgress.IsVisible = true;
        TxtUpdateStatus.Text = "Connecting to download server...";

        try
        {
            var tempFilePath = Path.Combine(Path.GetTempPath(), $"PunnyaHeartDesk_v{_availableUpdate.LatestVersion}.exe");
            var candidateUrls = new List<string>();
            if (!string.IsNullOrWhiteSpace(_availableUpdate.DownloadUrl)) candidateUrls.Add(_availableUpdate.DownloadUrl);
            if (!string.IsNullOrWhiteSpace(_availableUpdate.FallbackDownloadUrl) &&
                !string.Equals(_availableUpdate.FallbackDownloadUrl, _availableUpdate.DownloadUrl, StringComparison.OrdinalIgnoreCase))
            {
                candidateUrls.Add(_availableUpdate.FallbackDownloadUrl);
            }

            Exception? lastDownloadError = null;
            var downloadedValid = false;

            using var httpClient = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            foreach (var url in candidateUrls)
            {
                try
                {
                    await DownloadValidatedExecutableAsync(httpClient, url, tempFilePath);
                    downloadedValid = true;
                    break;
                }
                catch (Exception ex)
                {
                    lastDownloadError = ex;
                    Debug.WriteLine($"[SelfUpdate] Download failed from {url}: {ex.Message}");
                }
            }

            if (!downloadedValid)
            {
                throw lastDownloadError ?? new InvalidOperationException("No valid update package could be downloaded.");
            }

            TxtUpdateStatus.Text = "Download complete! Applying update and restarting...";
            PbUpdateProgress.Value = 100;
            TxtUpdatePercent.Text = "100%";

            await Task.Delay(800);

            // Safely clock out and flush telemetry before self-update restart
            if (TxtShiftState.Text == "Clocked In" || _shiftStartTime.HasValue)
            {
                try { await _syncWorker.SyncPendingBatchAsync(); } catch { }
                try { await _apiClient.ClockOutAsync(_stationId); } catch { }
            }

            ApplyInPlaceUpdateAndRestart(tempFilePath);
        }
        catch (Exception ex)
        {
            TxtUpdateStatus.Text = $"Update failed: {ex.Message}";
            BtnPerformUpdate.IsEnabled = true;
            BtnDismissUpdate.IsEnabled = true;
        }
        finally
        {
            _isDownloadingUpdate = false;
        }
    }

    private async Task DownloadValidatedExecutableAsync(HttpClient httpClient, string url, string destinationPath)
    {
        using var response = await httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();

        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (!string.IsNullOrWhiteSpace(mediaType) && mediaType.Contains("text/html", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Download server returned an HTML page instead of the application binary ({url}).");
        }

        var totalBytes = response.Content.Headers.ContentLength ?? -1L;
        var canReportProgress = totalBytes > 0;

        await using (var contentStream = await response.Content.ReadAsStreamAsync())
        await using (var fileStream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var buffer = new byte[81920];
            long totalRead = 0;
            int bytesRead;

            while ((bytesRead = await contentStream.ReadAsync(buffer, 0, buffer.Length)) > 0)
            {
                await fileStream.WriteAsync(buffer, 0, bytesRead);
                totalRead += bytesRead;

                if (canReportProgress)
                {
                    var percent = (int)Math.Round((double)totalRead / totalBytes * 100.0);
                    PbUpdateProgress.Value = percent;
                    TxtUpdatePercent.Text = $"{percent}%";
                    TxtUpdateStatus.Text = $"Downloading update ({(totalRead / (1024.0 * 1024.0)):F1} MB / {(totalBytes / (1024.0 * 1024.0)):F1} MB)...";
                }
            }
        }

        var info = new FileInfo(destinationPath);
        if (!info.Exists || info.Length < 1024 * 1024)
        {
            throw new InvalidOperationException("Downloaded update file is incomplete or corrupted.");
        }

        if (OperatingSystem.IsWindows())
        {
            await using (var fs = new FileStream(destinationPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var magic = new byte[2];
                var read = await fs.ReadAsync(magic, 0, 2);
                if (read < 2 || magic[0] != (byte)'M' || magic[1] != (byte)'Z')
                {
                    throw new InvalidOperationException("Downloaded file is not a valid Windows executable.");
                }
            }

            var downloadedVerInfo = FileVersionInfo.GetVersionInfo(destinationPath);
            var downloadedVersion = downloadedVerInfo.FileVersion ?? downloadedVerInfo.ProductVersion?.Split('+')[0];
            if (!string.IsNullOrWhiteSpace(downloadedVersion) && !IsNewerVersion(downloadedVersion, CurrentAppVersion))
            {
                try { File.Delete(destinationPath); } catch { }
                throw new InvalidOperationException(
                    $"Download server still hosts v{downloadedVersion} (same/older than v{CurrentAppVersion}). Please upload the latest portal zip to cPanel.");
            }
        }
    }

    private void ApplyInPlaceUpdateAndRestart(string newExePath)
    {
        var currentExePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
        if (string.IsNullOrEmpty(currentExePath))
        {
            Process.Start(new ProcessStartInfo { FileName = newExePath, UseShellExecute = true });
            PerformFullAppShutdown();
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            var updaterScript = Path.Combine(Path.GetTempPath(), "phf_self_updater.bat");
            var scriptContent = $@"@echo off
timeout /t 2 /nobreak > NUL
set /a tries=0
:retry
copy /y ""{newExePath}"" ""{currentExePath}"" > NUL 2>&1
if errorlevel 1 (
    set /a tries+=1
    if %tries% GEQ 25 goto fallback_launch
    timeout /t 1 /nobreak > NUL
    goto retry
)
del ""{newExePath}"" > NUL 2>&1
start """" ""{currentExePath}""
del ""%~f0"" > NUL 2>&1
exit
:fallback_launch
start """" ""{newExePath}""
del ""%~f0"" > NUL 2>&1
exit
";
            // Write without UTF-8 BOM so cmd.exe parses line 1 (@echo off) cleanly
            File.WriteAllText(updaterScript, scriptContent, new UTF8Encoding(false));

            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"\"{updaterScript}\"\"",
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                UseShellExecute = true
            });
        }
        else
        {
            var updaterScript = Path.Combine(Path.GetTempPath(), "phf_self_updater.sh");
            var scriptContent = $@"#!/bin/bash
sleep 2
cp -f ""{newExePath}"" ""{currentExePath}""
rm -f ""{newExePath}""
chmod +x ""{currentExePath}""
""{currentExePath}"" &
rm -f ""$0""
exit 0
";
            File.WriteAllText(updaterScript, scriptContent);
            try { Process.Start("chmod", $"+x \"{updaterScript}\"").WaitForExit(); } catch { }
            Process.Start(new ProcessStartInfo { FileName = "/bin/bash", Arguments = updaterScript, UseShellExecute = false });
        }

        PerformFullAppShutdown();
    }

    #endregion

    #region Account & Password Viewing / Self-Service Reset

    private static void SetPasswordMask(TextBox input, Button toggleBtn, bool masked, string showLabel = "👁", string hideLabel = "🙈")
    {
        input.PasswordChar = masked ? '•' : '\0';
        toggleBtn.Content = masked ? showLabel : hideLabel;
    }

    private static void TogglePasswordMask(TextBox input, Button toggleBtn, string showLabel = "👁", string hideLabel = "🙈")
    {
        var currentlyMasked = input.PasswordChar != '\0';
        SetPasswordMask(input, toggleBtn, masked: !currentlyMasked, showLabel, hideLabel);
    }

    private string? ResolveViewableSavedPassword()
    {
        var (savedUser, savedPass, remember) = CredentialStorage.LoadCredentials();

        if (_apiClient.IsAuthenticated && _currentUser != null)
        {
            if (!string.IsNullOrEmpty(_currentSessionPassword))
            {
                return _currentSessionPassword;
            }

            if (remember && !string.IsNullOrEmpty(savedPass) &&
                (string.Equals(savedUser, _currentUser.Email, StringComparison.OrdinalIgnoreCase) ||
                 (!string.IsNullOrWhiteSpace(_currentUser.Username) && string.Equals(savedUser, _currentUser.Username, StringComparison.OrdinalIgnoreCase))))
            {
                return savedPass;
            }

            return null;
        }

        // Logged-out LoginModal context
        if (!string.IsNullOrEmpty(TxtLoginPassword.Text))
        {
            return TxtLoginPassword.Text;
        }

        return remember && !string.IsNullOrEmpty(savedPass) ? savedPass : null;
    }

    private void SyncLocalWorkstationPassword(string identifier, string newPassword, bool saveToVault)
    {
        if (_apiClient.IsAuthenticated)
        {
            _currentSessionPassword = newPassword;
        }

        if (saveToVault && !string.IsNullOrWhiteSpace(identifier))
        {
            var (existingUser, _, existingRemember) = CredentialStorage.LoadCredentials();
            var saveUser = !string.IsNullOrWhiteSpace(existingUser) && existingRemember &&
                           _currentUser != null &&
                           (string.Equals(existingUser, _currentUser.Email, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(existingUser, _currentUser.Username, StringComparison.OrdinalIgnoreCase))
                ? existingUser
                : identifier.Trim();

            CredentialStorage.SaveCredentials(saveUser, newPassword, true);
            TxtLoginEmail.Text = saveUser;
            TxtLoginPassword.Text = newPassword;
            ChkRememberCredentials.IsChecked = true;
        }
        else if (!_apiClient.IsAuthenticated)
        {
            TxtLoginPassword.Text = newPassword;
        }
    }

    private void OpenMyPasswordModal(bool fromLoginScreen)
    {
        TxtMyPasswordError.IsVisible = false;
        TxtMyPasswordSuccess.IsVisible = false;

        var (savedUser, savedPass, remember) = CredentialStorage.LoadCredentials();
        var viewablePass = ResolveViewableSavedPassword();

        if (!fromLoginScreen && _apiClient.IsAuthenticated && _currentUser != null)
        {
            TxtMyPasswordModalTitle.Text = "Account & Password";
            var handle = string.IsNullOrWhiteSpace(_currentUser.Username)
                ? _currentUser.Email
                : $"{_currentUser.Username} • {_currentUser.Email}";
            TxtMyPasswordModalSubtitle.Text = $"{_currentUser.FullName} ({handle})";
            PnlSelfResetIdentifier.IsVisible = false;
            TxtSelfResetIdentifier.Text = _currentUser.Email;
            ChkUpdateRememberedPassword.IsChecked = remember || string.IsNullOrEmpty(savedUser);
        }
        else
        {
            TxtMyPasswordModalTitle.Text = "View Saved or Reset Password";
            TxtMyPasswordModalSubtitle.Text = "View your remembered password or verify current password to set a new one";
            PnlSelfResetIdentifier.IsVisible = true;
            TxtSelfResetIdentifier.Text = !string.IsNullOrWhiteSpace(TxtLoginEmail.Text)
                ? TxtLoginEmail.Text.Trim()
                : savedUser;
            ChkUpdateRememberedPassword.IsChecked = ChkRememberCredentials.IsChecked == true || remember;
        }

        if (!string.IsNullOrEmpty(viewablePass))
        {
            TxtSavedPasswordDisplay.Text = viewablePass;
            TxtSavedPasswordStatus.Text = !string.IsNullOrEmpty(_currentSessionPassword)
                ? "Active session password"
                : "Stored in encrypted vault";
            TxtSavedPasswordStatus.Foreground = new SolidColorBrush(Color.FromRgb(52, 199, 89));
            BtnToggleSavedPassword.IsEnabled = true;
            BtnCopySavedPassword.IsEnabled = true;
            BtnFillCurrentSavedPassword.IsVisible = true;
        }
        else
        {
            TxtSavedPasswordDisplay.Text = string.Empty;
            TxtSavedPasswordStatus.Text = "Not saved locally on this device";
            TxtSavedPasswordStatus.Foreground = new SolidColorBrush(Color.FromRgb(255, 159, 10));
            BtnToggleSavedPassword.IsEnabled = false;
            BtnCopySavedPassword.IsEnabled = false;
            BtnFillCurrentSavedPassword.IsVisible = false;
        }

        TxtSelfResetCurrentPassword.Text = string.Empty;
        TxtSelfResetNewPassword.Text = string.Empty;
        TxtSelfResetConfirmPassword.Text = string.Empty;

        SetPasswordMask(TxtSavedPasswordDisplay, BtnToggleSavedPassword, masked: true, "👁 Show", "🙈 Hide");
        SetPasswordMask(TxtSelfResetCurrentPassword, BtnToggleSelfResetCurrent, masked: true);
        SetPasswordMask(TxtSelfResetNewPassword, BtnToggleSelfResetNew, masked: true);
        SetPasswordMask(TxtSelfResetConfirmPassword, BtnToggleSelfResetConfirm, masked: true);

        BtnSubmitMyPasswordReset.IsEnabled = true;
        BtnSubmitMyPasswordReset.Content = "Save & Reset Password 🔑";
        MyPasswordModal.IsVisible = true;
    }

    private void BtnToggleLoginPassword_Click(object? sender, RoutedEventArgs e)
        => TogglePasswordMask(TxtLoginPassword, BtnToggleLoginPassword, "👁 Show", "🙈 Hide");

    private void BtnToggleEditStaffPassword_Click(object? sender, RoutedEventArgs e)
        => TogglePasswordMask(TxtEditStaffPassword, BtnToggleEditStaffPassword);

    private void BtnToggleAdminResetPassword_Click(object? sender, RoutedEventArgs e)
        => TogglePasswordMask(TxtResetPasswordNewPassword, BtnToggleAdminResetPassword);

    private void BtnOpenMyPassword_Click(object? sender, RoutedEventArgs e)
        => OpenMyPasswordModal(fromLoginScreen: !_apiClient.IsAuthenticated);

    private void BtnOpenLoginResetPassword_Click(object? sender, RoutedEventArgs e)
        => OpenMyPasswordModal(fromLoginScreen: true);

    private void BtnCloseMyPasswordModal_Click(object? sender, RoutedEventArgs e)
    {
        MyPasswordModal.IsVisible = false;
        SetPasswordMask(TxtSavedPasswordDisplay, BtnToggleSavedPassword, masked: true, "👁 Show", "🙈 Hide");
        TxtSelfResetCurrentPassword.Text = string.Empty;
        TxtSelfResetNewPassword.Text = string.Empty;
        TxtSelfResetConfirmPassword.Text = string.Empty;
    }

    private void BtnToggleSavedPassword_Click(object? sender, RoutedEventArgs e)
        => TogglePasswordMask(TxtSavedPasswordDisplay, BtnToggleSavedPassword, "👁 Show", "🙈 Hide");

    private async void BtnCopySavedPassword_Click(object? sender, RoutedEventArgs e)
    {
        var pass = TxtSavedPasswordDisplay.Text;
        if (string.IsNullOrEmpty(pass)) return;

        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard != null)
            {
                await clipboard.SetTextAsync(pass);
                ShowToast("📋 Password Copied", "Your password has been copied to the clipboard.");
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Clipboard] Copy failed: {ex.Message}");
        }
    }

    private void BtnFillCurrentSavedPassword_Click(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(TxtSavedPasswordDisplay.Text))
        {
            TxtSelfResetCurrentPassword.Text = TxtSavedPasswordDisplay.Text;
            TxtSelfResetNewPassword.Focus();
        }
    }

    private void BtnToggleSelfResetCurrent_Click(object? sender, RoutedEventArgs e)
        => TogglePasswordMask(TxtSelfResetCurrentPassword, BtnToggleSelfResetCurrent);

    private void BtnToggleSelfResetNew_Click(object? sender, RoutedEventArgs e)
        => TogglePasswordMask(TxtSelfResetNewPassword, BtnToggleSelfResetNew);

    private void BtnToggleSelfResetConfirm_Click(object? sender, RoutedEventArgs e)
        => TogglePasswordMask(TxtSelfResetConfirmPassword, BtnToggleSelfResetConfirm);

    private async void BtnSubmitMyPasswordReset_Click(object? sender, RoutedEventArgs e)
    {
        TxtMyPasswordError.IsVisible = false;
        TxtMyPasswordSuccess.IsVisible = false;

        var isLoggedIn = _apiClient.IsAuthenticated && _currentUser != null;
        var identifier = isLoggedIn
            ? _currentUser!.Email
            : (TxtSelfResetIdentifier.Text?.Trim() ?? string.Empty);
        var currentPassword = TxtSelfResetCurrentPassword.Text ?? string.Empty;
        var newPassword = TxtSelfResetNewPassword.Text?.Trim() ?? string.Empty;
        var confirmPassword = TxtSelfResetConfirmPassword.Text?.Trim() ?? string.Empty;

        if (!isLoggedIn && string.IsNullOrWhiteSpace(identifier))
        {
            TxtMyPasswordError.Text = "Please enter your username or email.";
            TxtMyPasswordError.IsVisible = true;
            return;
        }

        if (string.IsNullOrWhiteSpace(currentPassword))
        {
            TxtMyPasswordError.Text = "Please enter your current password.";
            TxtMyPasswordError.IsVisible = true;
            return;
        }

        if (newPassword.Length < 4)
        {
            TxtMyPasswordError.Text = "New password must be at least 4 characters long.";
            TxtMyPasswordError.IsVisible = true;
            return;
        }

        if (!string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
        {
            TxtMyPasswordError.Text = "New password and confirmation do not match.";
            TxtMyPasswordError.IsVisible = true;
            return;
        }

        BtnSubmitMyPasswordReset.IsEnabled = false;
        BtnSubmitMyPasswordReset.Content = "Updating Password...";

        try
        {
            var (success, message) = isLoggedIn
                ? await _apiClient.ChangePasswordAsync(currentPassword, newPassword)
                : await _apiClient.SelfResetPasswordAsync(identifier, currentPassword, newPassword);

            if (success)
            {
                var saveToVault = ChkUpdateRememberedPassword.IsChecked == true;
                SyncLocalWorkstationPassword(identifier, newPassword, saveToVault);

                TxtSavedPasswordDisplay.Text = newPassword;
                TxtSavedPasswordStatus.Text = saveToVault ? "Updated & saved to vault" : "Updated for current session";
                TxtSavedPasswordStatus.Foreground = new SolidColorBrush(Color.FromRgb(52, 199, 89));
                BtnToggleSavedPassword.IsEnabled = true;
                BtnCopySavedPassword.IsEnabled = true;
                BtnFillCurrentSavedPassword.IsVisible = true;

                TxtSelfResetCurrentPassword.Text = string.Empty;
                TxtSelfResetNewPassword.Text = string.Empty;
                TxtSelfResetConfirmPassword.Text = string.Empty;

                TxtMyPasswordSuccess.Text = "✓ " + message;
                TxtMyPasswordSuccess.IsVisible = true;
                ShowToast("🔑 Password Updated", message);
            }
            else
            {
                TxtMyPasswordError.Text = message;
                TxtMyPasswordError.IsVisible = true;
            }
        }
        catch (Exception ex)
        {
            TxtMyPasswordError.Text = $"Error: {ex.Message}";
            TxtMyPasswordError.IsVisible = true;
        }
        finally
        {
            BtnSubmitMyPasswordReset.IsEnabled = true;
            BtnSubmitMyPasswordReset.Content = "Save & Reset Password 🔑";
        }
    }

    #endregion
}
