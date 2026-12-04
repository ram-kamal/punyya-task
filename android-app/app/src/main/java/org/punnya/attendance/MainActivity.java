package org.punnya.attendance;

import android.Manifest;
import android.app.AlertDialog;
import android.app.DatePickerDialog;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.location.Location;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.view.LayoutInflater;
import android.view.View;
import android.widget.ArrayAdapter;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.EditText;
import android.widget.ImageButton;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.widget.ScrollView;
import android.widget.Spinner;
import android.widget.TextView;
import android.widget.Toast;

import androidx.annotation.NonNull;
import androidx.appcompat.app.AppCompatActivity;
import androidx.core.app.ActivityCompat;
import androidx.core.content.ContextCompat;
import androidx.recyclerview.widget.LinearLayoutManager;
import androidx.recyclerview.widget.RecyclerView;
import androidx.swiperefreshlayout.widget.SwipeRefreshLayout;

import com.google.android.material.switchmaterial.SwitchMaterial;
import com.google.android.material.textfield.TextInputEditText;

import org.punnya.attendance.api.ApiClient;
import org.punnya.attendance.api.Models;
import org.punnya.attendance.service.AttendanceFeedbackHelper;
import org.punnya.attendance.service.PreferencesManager;
import org.punnya.attendance.service.WifiAndLocationDetector;
import org.punnya.attendance.ui.LeaveAdapter;
import org.punnya.attendance.ui.TaskAdapter;

import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Calendar;
import java.util.List;
import java.util.Locale;

public class MainActivity extends AppCompatActivity implements WifiAndLocationDetector.DetectionListener {

    private static final int PERMISSION_REQ_CODE = 1001;

    private PreferencesManager prefs;
    private ApiClient apiClient;
    private WifiAndLocationDetector detector;

    // Views: Login
    private ScrollView layoutLogin;
    private TextInputEditText editLoginEmail, editLoginPassword;
    private CheckBox chkRememberCredentials;
    private Button btnLogin, btnLoginResetPassword;
    private ProgressBar progressLogin;
    private TextView txtLoginError;

    // Views: Shell & Navigation
    private LinearLayout layoutDashboardShell;
    private SwipeRefreshLayout swipeRefresh;
    private TextView txtHeaderUserName, txtHeaderUserEmail;
    private ImageButton btnSettings, btnLogout;
    private Button btnNavDesk, btnNavTasks, btnNavLeaves, btnNavAccount;

    // Tab Panels
    private LinearLayout panelTabDesk, panelTabTasks, panelTabLeaves, panelTabAccount;
    private String currentTab = "DESK";

    // Tab 1: Desk & Shift
    private SwitchMaterial switchAutoClockIn;
    private View viewWifiDot, viewLocationDot;
    private TextView txtWifiStatus, txtLocationStatus, txtPresenceGateSummary;
    private TextView txtShiftBadge, txtShiftTimer, txtWorkedToday, txtDeskTaskSummary;
    private Button btnClockIn, btnClockOut, btnQuickViewTasks;

    // Tab 2: Tasks
    private TextView txtTaskCount, txtEmptyTasks;
    private RecyclerView recyclerTasks;
    private TaskAdapter taskAdapter;
    private String currentActiveTaskCode = "";

    // Tab 3: Leaves
    private Button btnOpenApplyLeave;
    private TextView txtEmptyLeaves;
    private RecyclerView recyclerLeaves;
    private LeaveAdapter leaveAdapter;

    // Tab 4: Account & Password
    private TextView txtAccountProfileDetails, txtAccountSavedPassStatus;
    private TextInputEditText editAccountSavedPass, editAccountCurrentPass, editAccountNewPass, editAccountConfirmPass;
    private CheckBox chkAccountSaveRemember;
    private Button btnCopyAccountSavedPass, btnAccountUseSavedPass, btnAccountSubmitReset;

    // Timers & State
    private final Handler timerHandler = new Handler(Looper.getMainLooper());
    private Runnable timerRunnable;
    private Runnable heartbeatRunnable;
    private boolean isClockedIn = false;
    private boolean isClockActionInFlight = false;
    private long clockInEpoch = 0;
    private int priorSecondsToday = 0;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_main);

        prefs = new PreferencesManager(this);
        apiClient = new ApiClient(prefs.getApiUrl());
        detector = new WifiAndLocationDetector(this, prefs);
        detector.setListener(this);

        initViews();
        setupListeners();
        checkPermissions();

        if (prefs.isLoggedIn()) {
            showDashboard();
        } else {
            showLogin();
        }
    }

    private void initViews() {
        // Login
        layoutLogin = findViewById(R.id.layoutLogin);
        editLoginEmail = findViewById(R.id.editLoginEmail);
        editLoginPassword = findViewById(R.id.editLoginPassword);
        chkRememberCredentials = findViewById(R.id.chkRememberCredentials);
        btnLogin = findViewById(R.id.btnLogin);
        btnLoginResetPassword = findViewById(R.id.btnLoginResetPassword);
        progressLogin = findViewById(R.id.progressLogin);
        txtLoginError = findViewById(R.id.txtLoginError);

        // Shell
        layoutDashboardShell = findViewById(R.id.layoutDashboardShell);
        swipeRefresh = findViewById(R.id.swipeRefresh);
        txtHeaderUserName = findViewById(R.id.txtHeaderUserName);
        txtHeaderUserEmail = findViewById(R.id.txtHeaderUserEmail);
        btnSettings = findViewById(R.id.btnSettings);
        btnLogout = findViewById(R.id.btnLogout);
        btnNavDesk = findViewById(R.id.btnNavDesk);
        btnNavTasks = findViewById(R.id.btnNavTasks);
        btnNavLeaves = findViewById(R.id.btnNavLeaves);
        btnNavAccount = findViewById(R.id.btnNavAccount);

        // Tabs
        panelTabDesk = findViewById(R.id.panelTabDesk);
        panelTabTasks = findViewById(R.id.panelTabTasks);
        panelTabLeaves = findViewById(R.id.panelTabLeaves);
        panelTabAccount = findViewById(R.id.panelTabAccount);

        // Desk
        switchAutoClockIn = findViewById(R.id.switchAutoClockIn);
        viewWifiDot = findViewById(R.id.viewWifiDot);
        viewLocationDot = findViewById(R.id.viewLocationDot);
        txtWifiStatus = findViewById(R.id.txtWifiStatus);
        txtLocationStatus = findViewById(R.id.txtLocationStatus);
        txtPresenceGateSummary = findViewById(R.id.txtPresenceGateSummary);
        txtShiftBadge = findViewById(R.id.txtShiftBadge);
        txtShiftTimer = findViewById(R.id.txtShiftTimer);
        txtWorkedToday = findViewById(R.id.txtWorkedToday);
        txtDeskTaskSummary = findViewById(R.id.txtDeskTaskSummary);
        btnClockIn = findViewById(R.id.btnClockIn);
        btnClockOut = findViewById(R.id.btnClockOut);
        btnQuickViewTasks = findViewById(R.id.btnQuickViewTasks);

        // Tasks
        txtTaskCount = findViewById(R.id.txtTaskCount);
        txtEmptyTasks = findViewById(R.id.txtEmptyTasks);
        recyclerTasks = findViewById(R.id.recyclerTasks);
        recyclerTasks.setLayoutManager(new LinearLayoutManager(this));
        taskAdapter = new TaskAdapter(new TaskAdapter.TaskActionCallback() {
            @Override
            public void onUpdateStatus(Models.TaskItem task, String nextStatus) {
                updateTaskStatus(task.id, nextStatus);
            }

            @Override
            public void onAttachDeliverable(Models.TaskItem task) {
                showAttachDeliverableDialog(task);
            }
        });
        recyclerTasks.setAdapter(taskAdapter);

        // Leaves
        btnOpenApplyLeave = findViewById(R.id.btnOpenApplyLeave);
        txtEmptyLeaves = findViewById(R.id.txtEmptyLeaves);
        recyclerLeaves = findViewById(R.id.recyclerLeaves);
        recyclerLeaves.setLayoutManager(new LinearLayoutManager(this));
        leaveAdapter = new LeaveAdapter();
        recyclerLeaves.setAdapter(leaveAdapter);

        // Account
        txtAccountProfileDetails = findViewById(R.id.txtAccountProfileDetails);
        txtAccountSavedPassStatus = findViewById(R.id.txtAccountSavedPassStatus);
        editAccountSavedPass = findViewById(R.id.editAccountSavedPass);
        editAccountCurrentPass = findViewById(R.id.editAccountCurrentPass);
        editAccountNewPass = findViewById(R.id.editAccountNewPass);
        editAccountConfirmPass = findViewById(R.id.editAccountConfirmPass);
        chkAccountSaveRemember = findViewById(R.id.chkAccountSaveRemember);
        btnCopyAccountSavedPass = findViewById(R.id.btnCopyAccountSavedPass);
        btnAccountUseSavedPass = findViewById(R.id.btnAccountUseSavedPass);
        btnAccountSubmitReset = findViewById(R.id.btnAccountSubmitReset);

        switchAutoClockIn.setChecked(prefs.isAutoClockInEnabled());
    }

    private void setupListeners() {
        btnLogin.setOnClickListener(v -> attemptLogin());
        btnLoginResetPassword.setOnClickListener(v -> showLoginResetPasswordDialog());

        btnLogout.setOnClickListener(v -> {
            new AlertDialog.Builder(this)
                .setTitle("Sign Out")
                .setMessage("Are you sure you want to sign out?")
                .setPositiveButton("Sign Out", (d, w) -> performLogout())
                .setNegativeButton("Cancel", null)
                .show();
        });

        btnSettings.setOnClickListener(v -> showSettingsDialog());

        switchAutoClockIn.setOnCheckedChangeListener((b, isChecked) -> {
            prefs.setAutoClockInEnabled(isChecked);
            Toast.makeText(this, isChecked ? "Auto clock-in enabled" : "Auto clock-in disabled", Toast.LENGTH_SHORT).show();
        });

        btnClockIn.setOnClickListener(v -> attemptManualClockIn());

        btnClockOut.setOnClickListener(v -> {
            new AlertDialog.Builder(this)
                .setTitle("Drop-In Clock Out")
                .setMessage("Clock out and conclude your shift segment?")
                .setPositiveButton("Clock Out", (d, w) -> performClockOut())
                .setNegativeButton("Keep Working", null)
                .show();
        });

        btnQuickViewTasks.setOnClickListener(v -> switchTab("TASKS"));
        btnNavDesk.setOnClickListener(v -> switchTab("DESK"));
        btnNavTasks.setOnClickListener(v -> switchTab("TASKS"));
        btnNavLeaves.setOnClickListener(v -> switchTab("LEAVES"));
        btnNavAccount.setOnClickListener(v -> switchTab("ACCOUNT"));

        btnOpenApplyLeave.setOnClickListener(v -> showApplyLeaveDialog());

        btnCopyAccountSavedPass.setOnClickListener(v -> copyTextToClipboard(prefs.getViewablePassword()));
        btnAccountUseSavedPass.setOnClickListener(v -> {
            String saved = prefs.getViewablePassword();
            if (!saved.isEmpty()) {
                editAccountCurrentPass.setText(saved);
                editAccountNewPass.requestFocus();
            }
        });
        btnAccountSubmitReset.setOnClickListener(v -> attemptAccountPasswordReset());

        swipeRefresh.setOnRefreshListener(this::refreshData);
    }

    private void switchTab(String tab) {
        currentTab = tab;
        panelTabDesk.setVisibility("DESK".equals(tab) ? View.VISIBLE : View.GONE);
        panelTabTasks.setVisibility("TASKS".equals(tab) ? View.VISIBLE : View.GONE);
        panelTabLeaves.setVisibility("LEAVES".equals(tab) ? View.VISIBLE : View.GONE);
        panelTabAccount.setVisibility("ACCOUNT".equals(tab) ? View.VISIBLE : View.GONE);

        int activeColor = ContextCompat.getColor(this, R.color.accent);
        int inactiveColor = ContextCompat.getColor(this, R.color.text_secondary);

        btnNavDesk.setTextColor("DESK".equals(tab) ? activeColor : inactiveColor);
        btnNavTasks.setTextColor("TASKS".equals(tab) ? activeColor : inactiveColor);
        btnNavLeaves.setTextColor("LEAVES".equals(tab) ? activeColor : inactiveColor);
        btnNavAccount.setTextColor("ACCOUNT".equals(tab) ? activeColor : inactiveColor);

        if ("ACCOUNT".equals(tab)) {
            populateAccountTab();
        } else if ("LEAVES".equals(tab)) {
            loadLeaves();
        } else if ("TASKS".equals(tab)) {
            loadTasks();
        }
    }

    private void checkPermissions() {
        List<String> needed = new ArrayList<>();
        if (ContextCompat.checkSelfPermission(this, Manifest.permission.ACCESS_FINE_LOCATION) != PackageManager.PERMISSION_GRANTED) {
            needed.add(Manifest.permission.ACCESS_FINE_LOCATION);
        }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            if (ContextCompat.checkSelfPermission(this, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED) {
                needed.add(Manifest.permission.POST_NOTIFICATIONS);
            }
        }
        if (!needed.isEmpty()) {
            ActivityCompat.requestPermissions(this, needed.toArray(new String[0]), PERMISSION_REQ_CODE);
        }
    }

    @Override
    public void onRequestPermissionsResult(int requestCode, @NonNull String[] permissions, @NonNull int[] grantResults) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode == PERMISSION_REQ_CODE) {
            detector.startMonitoring();
        }
    }

    @Override
    protected void onResume() {
        super.onResume();
        if (prefs.isLoggedIn()) {
            detector.startMonitoring();
            startHeartbeatLoop();
            refreshData();
        }
    }

    @Override
    protected void onPause() {
        super.onPause();
        detector.stopMonitoring();
        stopHeartbeatLoop();
    }

    private void showLogin() {
        stopShiftTimer();
        stopHeartbeatLoop();
        layoutLogin.setVisibility(View.VISIBLE);
        layoutDashboardShell.setVisibility(View.GONE);
        txtLoginError.setVisibility(View.GONE);

        if (prefs.isRememberCredentials() && !prefs.getSavedIdentifier().isEmpty()) {
            editLoginEmail.setText(prefs.getSavedIdentifier());
            editLoginPassword.setText(prefs.getSavedPassword());
            chkRememberCredentials.setChecked(true);
        } else {
            editLoginEmail.setText("");
            editLoginPassword.setText("");
            chkRememberCredentials.setChecked(true);
        }
    }

    private void showDashboard() {
        layoutLogin.setVisibility(View.GONE);
        layoutDashboardShell.setVisibility(View.VISIBLE);

        txtHeaderUserName.setText(prefs.getUserName());
        txtHeaderUserEmail.setText(prefs.getUserEmail() + " • " + prefs.getWorkMode());

        switchTab("DESK");
        updatePresenceGateSummary();
        detector.startMonitoring();
        startHeartbeatLoop();
        refreshData();
    }

    private void performLogout() {
        stopShiftTimer();
        stopHeartbeatLoop();
        detector.stopMonitoring();
        prefs.clearAuth();
        showLogin();
    }

    private void handleUnauthorizedError() {
        Toast.makeText(this, "Session expired. Please sign in again.", Toast.LENGTH_LONG).show();
        performLogout();
    }

    private void attemptLogin() {
        String identifier = editLoginEmail.getText() != null ? editLoginEmail.getText().toString().trim() : "";
        String pass = editLoginPassword.getText() != null ? editLoginPassword.getText().toString() : "";

        if (identifier.isEmpty() || pass.isEmpty()) {
            txtLoginError.setText("Please enter both username/email and password.");
            txtLoginError.setVisibility(View.VISIBLE);
            return;
        }

        txtLoginError.setVisibility(View.GONE);
        btnLogin.setEnabled(false);
        progressLogin.setVisibility(View.VISIBLE);

        apiClient.login(identifier, pass, new Models.ApiCallback<Models.LoginResult>() {
            @Override
            public void onSuccess(Models.LoginResult res) {
                btnLogin.setEnabled(true);
                progressLogin.setVisibility(View.GONE);

                prefs.setToken(res.token);
                prefs.setUserId(res.userId);
                prefs.setUserEmail(res.email);
                prefs.setUsername(res.username);
                prefs.setUserName(res.fullName != null && !res.fullName.isEmpty() ? res.fullName : res.email);
                prefs.setUserRole(res.role);
                prefs.setWorkMode(res.workMode);
                prefs.setStationId(res.stationId);
                prefs.saveCredentials(identifier, pass, chkRememberCredentials.isChecked());

                showDashboard();
            }

            @Override
            public void onError(String error) {
                btnLogin.setEnabled(true);
                progressLogin.setVisibility(View.GONE);
                txtLoginError.setText(error);
                txtLoginError.setVisibility(View.VISIBLE);
            }
        });
    }

    private void refreshData() {
        if (!prefs.isLoggedIn()) {
            swipeRefresh.setRefreshing(false);
            return;
        }

        swipeRefresh.setRefreshing(true);
        String token = prefs.getToken();

        apiClient.getCurrentShift(token, new Models.ApiCallback<Models.ShiftInfo>() {
            @Override
            public void onSuccess(Models.ShiftInfo info) {
                updateShiftUI(info);
                swipeRefresh.setRefreshing(false);
                dispatchHeartbeat();
            }

            @Override
            public void onError(String error) {
                swipeRefresh.setRefreshing(false);
                if (ApiClient.ERR_UNAUTHORIZED.equals(error)) {
                    handleUnauthorizedError();
                }
            }
        });

        loadTasks();
        loadLeaves();
        detector.checkCurrentStatus();
    }

    private void loadTasks() {
        if (!prefs.isLoggedIn()) return;
        apiClient.getMyTasks(prefs.getToken(), prefs.getUserId(), new Models.ApiCallback<List<Models.TaskItem>>() {
            @Override
            public void onSuccess(List<Models.TaskItem> tasks) {
                taskAdapter.setTasks(tasks);
                int openCount = 0;
                currentActiveTaskCode = "";
                for (Models.TaskItem t : tasks) {
                    if (!"COMPLETED".equalsIgnoreCase(t.status)) {
                        openCount++;
                    }
                    if ("IN_PROGRESS".equalsIgnoreCase(t.status) && currentActiveTaskCode.isEmpty()) {
                        currentActiveTaskCode = t.taskCode != null ? t.taskCode : "";
                    }
                }
                txtTaskCount.setText(tasks.size() + (tasks.size() == 1 ? " task" : " tasks"));
                txtDeskTaskSummary.setText(openCount + (openCount == 1 ? " open task" : " open tasks") + " (" + tasks.size() + " total)");
                txtEmptyTasks.setVisibility(tasks.isEmpty() ? View.VISIBLE : View.GONE);
            }

            @Override
            public void onError(String error) {
                if (ApiClient.ERR_UNAUTHORIZED.equals(error)) handleUnauthorizedError();
            }
        });
    }

    private void loadLeaves() {
        if (!prefs.isLoggedIn()) return;
        apiClient.getMyLeaves(prefs.getToken(), new Models.ApiCallback<List<Models.LeaveItem>>() {
            @Override
            public void onSuccess(List<Models.LeaveItem> leaves) {
                leaveAdapter.setLeaves(leaves);
                txtEmptyLeaves.setVisibility(leaves.isEmpty() ? View.VISIBLE : View.GONE);
            }

            @Override
            public void onError(String error) {
                if (ApiClient.ERR_UNAUTHORIZED.equals(error)) handleUnauthorizedError();
            }
        });
    }

    private void updateShiftUI(Models.ShiftInfo info) {
        isClockedIn = info.isClockedIn;
        prefs.setClockedIn(isClockedIn);
        priorSecondsToday = info.priorSecondsToday;

        if (isClockedIn) {
            clockInEpoch = info.clockInEpoch > 0 ? info.clockInEpoch : System.currentTimeMillis();
            prefs.setClockInEpoch(clockInEpoch);

            txtShiftBadge.setText("CLOCKED IN (ACTIVE SHIFT)");
            txtShiftBadge.setTextColor(ContextCompat.getColor(this, R.color.status_green));
            txtShiftBadge.setBackgroundColor(Color.parseColor("#132A1C"));

            btnClockIn.setVisibility(View.GONE);
            btnClockOut.setVisibility(View.VISIBLE);
            startShiftTimer();
        } else {
            stopShiftTimer();
            txtShiftBadge.setText("NOT CLOCKED IN");
            txtShiftBadge.setTextColor(ContextCompat.getColor(this, R.color.status_red));
            txtShiftBadge.setBackgroundColor(Color.parseColor("#2E1416"));

            long totalSeconds = info.totalSecondsToday;
            long s = totalSeconds % 60;
            long m = (totalSeconds / 60) % 60;
            long h = totalSeconds / 3600;
            txtShiftTimer.setText(String.format(Locale.getDefault(), "%02d:%02d:%02d", h, m, s));

            btnClockIn.setVisibility(View.VISIBLE);
            btnClockOut.setVisibility(View.GONE);
        }

        String formatted = info.totalTimeFormatted != null && !info.totalTimeFormatted.isEmpty() ? info.totalTimeFormatted : "0h 0m";
        txtWorkedToday.setText(String.format(Locale.getDefault(), "Today: %.1f hrs total (%s)", info.totalHoursToday, formatted));
    }

    private void startShiftTimer() {
        stopShiftTimer();
        timerRunnable = new Runnable() {
            @Override
            public void run() {
                if (!isClockedIn) return;
                long sessionMillis = Math.max(0, System.currentTimeMillis() - clockInEpoch);
                long totalMillis = (priorSecondsToday * 1000L) + sessionMillis;
                long seconds = (totalMillis / 1000) % 60;
                long minutes = (totalMillis / (1000 * 60)) % 60;
                long hours = totalMillis / (1000 * 60 * 60);

                txtShiftTimer.setText(String.format(Locale.getDefault(), "%02d:%02d:%02d", hours, minutes, seconds));
                timerHandler.postDelayed(this, 1000);
            }
        };
        timerHandler.post(timerRunnable);
    }

    private void stopShiftTimer() {
        if (timerRunnable != null) {
            timerHandler.removeCallbacks(timerRunnable);
            timerRunnable = null;
        }
    }

    private void startHeartbeatLoop() {
        stopHeartbeatLoop();
        heartbeatRunnable = new Runnable() {
            @Override
            public void run() {
                if (prefs.isLoggedIn() && isClockedIn) {
                    dispatchHeartbeat();
                }
                timerHandler.postDelayed(this, 60000);
            }
        };
        timerHandler.postDelayed(heartbeatRunnable, 15000);
    }

    private void stopHeartbeatLoop() {
        if (heartbeatRunnable != null) {
            timerHandler.removeCallbacks(heartbeatRunnable);
            heartbeatRunnable = null;
        }
    }

    private String resolveStationId() {
        if (prefs.isRemoteWorkMode()) {
            if (!prefs.getStationId().isEmpty()) return prefs.getStationId();
            String u = !prefs.getUsername().isEmpty() ? prefs.getUsername() : "WFH";
            return "MOBILE-WFH-" + u.toUpperCase(Locale.ROOT);
        }
        String ssid = detector.getCurrentWifiSSID();
        if (detector.isOfficeWifiConnected() && !ssid.isEmpty()) {
            return "MOBILE-" + ssid.replace(" ", "_").toUpperCase(Locale.ROOT);
        }
        return !prefs.getStationId().isEmpty() ? prefs.getStationId() : "MOBILE-APP";
    }

    private void dispatchHeartbeat() {
        if (!prefs.isLoggedIn() || !isClockedIn) return;
        String stationId = resolveStationId();
        String ssid = detector.getCurrentWifiSSID();
        String contextLabel = detector.isOfficeWifiConnected()
            ? "Android Desk • Office Wi-Fi (" + ssid + ")"
            : (prefs.isRemoteWorkMode() ? "Android Desk • Remote WFH" : "Android Desk • Mobile");
        apiClient.sendHeartbeat(
            prefs.getToken(),
            stationId,
            prefs.getUserId(),
            prefs.getUserEmail(),
            prefs.getUserName(),
            currentActiveTaskCode,
            contextLabel,
            "ACTIVE"
        );
    }

    private void attemptManualClockIn() {
        if (isClockActionInFlight) return;

        if (detector.isMockLocationDetected()) {
            new AlertDialog.Builder(this)
                .setTitle("Mock GPS Blocked")
                .setMessage("Mock or Fake GPS location provider detected. Disable mock location apps before clocking in.")
                .setPositiveButton("OK", null)
                .show();
            return;
        }

        boolean remoteAllowed = prefs.isRemoteWorkMode();
        boolean officeVerified = detector.isOfficeWifiConnected() || detector.isInsideOfficeGeofence();

        if (!remoteAllowed && prefs.isStrictOfficePresenceRequired() && !officeVerified) {
            new AlertDialog.Builder(this)
                .setTitle("Office Presence Required")
                .setMessage("Connect to an authorized Office Wi-Fi network (" + prefs.getOfficeWifiSsids() + ") or step inside the clinic geo-fence (" + prefs.getOfficeRadiusMeters() + "m) to clock in.\n\nYou can adjust Office Wi-Fi / coordinates in Settings ⚙.")
                .setPositiveButton("Open Settings", (d, w) -> showSettingsDialog())
                .setNegativeButton("Cancel", null)
                .show();
            return;
        }

        performClockIn(false);
    }

    private void performClockIn(boolean isAuto) {
        if (isClockActionInFlight) return;
        isClockActionInFlight = true;

        String token = prefs.getToken();
        String currentSsid = detector.getCurrentWifiSSID();
        String stationId = resolveStationId();

        btnClockIn.setEnabled(false);
        apiClient.clockIn(token, stationId, new Models.ApiCallback<Models.ShiftInfo>() {
            @Override
            public void onSuccess(Models.ShiftInfo shift) {
                isClockActionInFlight = false;
                btnClockIn.setEnabled(true);
                updateShiftUI(shift);
                dispatchHeartbeat();
                AttendanceFeedbackHelper.vibrateSuccess(MainActivity.this);

                String msg = isAuto
                    ? "Auto-clocked in via Office Wi-Fi (" + currentSsid + ")"
                    : "Shift clocked in successfully!";
                Toast.makeText(MainActivity.this, "✓ " + msg, Toast.LENGTH_LONG).show();
                if (isAuto) {
                    AttendanceFeedbackHelper.showAttendanceNotification(MainActivity.this, "Office Shift Started", msg);
                }
            }

            @Override
            public void onError(String error) {
                isClockActionInFlight = false;
                btnClockIn.setEnabled(true);
                if (ApiClient.ERR_UNAUTHORIZED.equals(error)) {
                    handleUnauthorizedError();
                } else {
                    Toast.makeText(MainActivity.this, "Clock In Error: " + error, Toast.LENGTH_LONG).show();
                }
            }
        });
    }

    private void performClockOut() {
        if (isClockActionInFlight) return;
        isClockActionInFlight = true;

        String token = prefs.getToken();
        btnClockOut.setEnabled(false);

        apiClient.clockOut(token, resolveStationId(), new Models.ApiCallback<Models.ShiftInfo>() {
            @Override
            public void onSuccess(Models.ShiftInfo shift) {
                isClockActionInFlight = false;
                btnClockOut.setEnabled(true);
                updateShiftUI(shift);
                AttendanceFeedbackHelper.vibrateSuccess(MainActivity.this);
                Toast.makeText(MainActivity.this, "✓ Shift clocked out cleanly!", Toast.LENGTH_LONG).show();
            }

            @Override
            public void onError(String error) {
                isClockActionInFlight = false;
                btnClockOut.setEnabled(true);
                if (ApiClient.ERR_UNAUTHORIZED.equals(error)) {
                    handleUnauthorizedError();
                } else {
                    Toast.makeText(MainActivity.this, "Clock Out Error: " + error, Toast.LENGTH_LONG).show();
                }
            }
        });
    }

    private void updateTaskStatus(String taskId, String status) {
        apiClient.updateTaskStatus(prefs.getToken(), taskId, status, new Models.ApiCallback<Boolean>() {
            @Override
            public void onSuccess(Boolean result) {
                AttendanceFeedbackHelper.vibrateSuccess(MainActivity.this);
                Toast.makeText(MainActivity.this, "✓ Task status updated", Toast.LENGTH_SHORT).show();
                loadTasks();
            }

            @Override
            public void onError(String error) {
                if (ApiClient.ERR_UNAUTHORIZED.equals(error)) {
                    handleUnauthorizedError();
                } else {
                    Toast.makeText(MainActivity.this, "Task update failed: " + error, Toast.LENGTH_LONG).show();
                }
            }
        });
    }

    private void showAttachDeliverableDialog(Models.TaskItem task) {
        View view = LayoutInflater.from(this).inflate(R.layout.dialog_attach_proof, null);
        TextView txtName = view.findViewById(R.id.txtAttachTaskName);
        EditText editUrl = view.findViewById(R.id.editDeliverableUrl);
        EditText editLabel = view.findViewById(R.id.editDeliverableLabel);

        String codePrefix = (task.taskCode != null && !task.taskCode.isEmpty()) ? task.taskCode + ": " : "";
        txtName.setText(codePrefix + task.title);

        new AlertDialog.Builder(this)
            .setView(view)
            .setPositiveButton("Attach & Refresh", (d, w) -> {
                String url = editUrl.getText().toString().trim();
                String label = editLabel.getText().toString().trim();
                if (url.isEmpty()) {
                    Toast.makeText(this, "Please enter a deliverable link or URL.", Toast.LENGTH_SHORT).show();
                    return;
                }
                apiClient.attachDeliverableLink(prefs.getToken(), task.id, url, label, new Models.ApiCallback<Boolean>() {
                    @Override
                    public void onSuccess(Boolean result) {
                        Toast.makeText(MainActivity.this, "✓ Deliverable proof attached", Toast.LENGTH_SHORT).show();
                        loadTasks();
                    }

                    @Override
                    public void onError(String error) {
                        Toast.makeText(MainActivity.this, "Attach failed: " + error, Toast.LENGTH_LONG).show();
                    }
                });
            })
            .setNegativeButton("Cancel", null)
            .show();
    }

    private void showApplyLeaveDialog() {
        View view = LayoutInflater.from(this).inflate(R.layout.dialog_apply_leave, null);
        Spinner spinnerType = view.findViewById(R.id.spinnerLeaveType);
        Button btnStart = view.findViewById(R.id.btnPickStartDate);
        Button btnEnd = view.findViewById(R.id.btnPickEndDate);
        EditText editReason = view.findViewById(R.id.editLeaveReason);

        String[] types = new String[] { "CASUAL", "SICK", "ANNUAL", "UNPAID" };
        ArrayAdapter<String> adapter = new ArrayAdapter<>(this, android.R.layout.simple_spinner_dropdown_item, types);
        spinnerType.setAdapter(adapter);

        final Calendar startCal = Calendar.getInstance();
        final Calendar endCal = Calendar.getInstance();
        final SimpleDateFormat displayFmt = new SimpleDateFormat("yyyy-MM-dd", Locale.US);
        final SimpleDateFormat isoFmt = new SimpleDateFormat("yyyy-MM-dd'T'00:00:00'Z'", Locale.US);

        btnStart.setText("From: " + displayFmt.format(startCal.getTime()));
        btnEnd.setText("To: " + displayFmt.format(endCal.getTime()));

        btnStart.setOnClickListener(v -> new DatePickerDialog(this, (dp, y, m, d) -> {
            startCal.set(y, m, d);
            if (endCal.before(startCal)) {
                endCal.set(y, m, d);
                btnEnd.setText("To: " + displayFmt.format(endCal.getTime()));
            }
            btnStart.setText("From: " + displayFmt.format(startCal.getTime()));
        }, startCal.get(Calendar.YEAR), startCal.get(Calendar.MONTH), startCal.get(Calendar.DAY_OF_MONTH)).show());

        btnEnd.setOnClickListener(v -> new DatePickerDialog(this, (dp, y, m, d) -> {
            endCal.set(y, m, d);
            btnEnd.setText("To: " + displayFmt.format(endCal.getTime()));
        }, endCal.get(Calendar.YEAR), endCal.get(Calendar.MONTH), endCal.get(Calendar.DAY_OF_MONTH)).show());

        new AlertDialog.Builder(this)
            .setView(view)
            .setPositiveButton("Submit Leave", (d, w) -> {
                String reason = editReason.getText().toString().trim();
                if (reason.isEmpty()) {
                    Toast.makeText(this, "Please enter a reason for leave.", Toast.LENGTH_SHORT).show();
                    return;
                }
                String leaveType = spinnerType.getSelectedItem().toString();
                apiClient.applyLeave(
                    prefs.getToken(),
                    leaveType,
                    isoFmt.format(startCal.getTime()),
                    isoFmt.format(endCal.getTime()),
                    reason,
                    new Models.ApiCallback<Boolean>() {
                        @Override
                        public void onSuccess(Boolean res) {
                            Toast.makeText(MainActivity.this, "✓ Leave request submitted!", Toast.LENGTH_LONG).show();
                            loadLeaves();
                        }

                        @Override
                        public void onError(String error) {
                            Toast.makeText(MainActivity.this, "Failed: " + error, Toast.LENGTH_LONG).show();
                        }
                    });
            })
            .setNegativeButton("Cancel", null)
            .show();
    }

    private void populateAccountTab() {
        String handle = prefs.getUsername().isEmpty() ? prefs.getUserEmail() : prefs.getUsername() + " • " + prefs.getUserEmail();
        txtAccountProfileDetails.setText(
            "Name: " + prefs.getUserName() + "\n" +
            "Account: " + handle + "\n" +
            "Role: " + prefs.getUserRole() + "   •   Mode: " + prefs.getWorkMode()
        );

        String viewable = prefs.getViewablePassword();
        if (!viewable.isEmpty()) {
            editAccountSavedPass.setText(viewable);
            txtAccountSavedPassStatus.setText("Saved on device");
            txtAccountSavedPassStatus.setTextColor(ContextCompat.getColor(this, R.color.status_green));
            btnCopyAccountSavedPass.setEnabled(true);
            btnAccountUseSavedPass.setVisibility(View.VISIBLE);
        } else {
            editAccountSavedPass.setText("");
            txtAccountSavedPassStatus.setText("Not saved locally");
            txtAccountSavedPassStatus.setTextColor(ContextCompat.getColor(this, R.color.status_amber));
            btnCopyAccountSavedPass.setEnabled(false);
            btnAccountUseSavedPass.setVisibility(View.GONE);
        }

        chkAccountSaveRemember.setChecked(prefs.isRememberCredentials());
    }

    private void attemptAccountPasswordReset() {
        String current = editAccountCurrentPass.getText() != null ? editAccountCurrentPass.getText().toString() : "";
        String next = editAccountNewPass.getText() != null ? editAccountNewPass.getText().toString().trim() : "";
        String confirm = editAccountConfirmPass.getText() != null ? editAccountConfirmPass.getText().toString().trim() : "";

        if (current.isEmpty()) {
            Toast.makeText(this, "Enter your current password.", Toast.LENGTH_SHORT).show();
            return;
        }
        if (next.length() < 4) {
            Toast.makeText(this, "New password must be at least 4 characters.", Toast.LENGTH_SHORT).show();
            return;
        }
        if (!next.equals(confirm)) {
            Toast.makeText(this, "New password and confirmation do not match.", Toast.LENGTH_SHORT).show();
            return;
        }

        btnAccountSubmitReset.setEnabled(false);
        btnAccountSubmitReset.setText("Updating Password...");

        apiClient.changePassword(prefs.getToken(), current, next, new Models.ApiCallback<Models.ActionResult>() {
            @Override
            public void onSuccess(Models.ActionResult result) {
                btnAccountSubmitReset.setEnabled(true);
                btnAccountSubmitReset.setText("Save & Reset Password 🔑");
                prefs.updatePasswordLocally(next, chkAccountSaveRemember.isChecked());

                editAccountCurrentPass.setText("");
                editAccountNewPass.setText("");
                editAccountConfirmPass.setText("");
                populateAccountTab();

                Toast.makeText(MainActivity.this, "✓ " + result.message, Toast.LENGTH_LONG).show();
            }

            @Override
            public void onError(String error) {
                btnAccountSubmitReset.setEnabled(true);
                btnAccountSubmitReset.setText("Save & Reset Password 🔑");
                Toast.makeText(MainActivity.this, error, Toast.LENGTH_LONG).show();
            }
        });
    }

    private void showLoginResetPasswordDialog() {
        View view = LayoutInflater.from(this).inflate(R.layout.dialog_password_reset, null);
        TextInputEditText editSaved = view.findViewById(R.id.editDialogSavedPass);
        Button btnCopy = view.findViewById(R.id.btnDialogCopySavedPass);
        EditText editId = view.findViewById(R.id.editDialogResetIdentifier);
        TextInputEditText editCur = view.findViewById(R.id.editDialogResetCurrentPass);
        TextInputEditText editNew = view.findViewById(R.id.editDialogResetNewPass);
        TextInputEditText editConfirm = view.findViewById(R.id.editDialogResetConfirmPass);

        String savedId = editLoginEmail.getText() != null && !editLoginEmail.getText().toString().trim().isEmpty()
            ? editLoginEmail.getText().toString().trim()
            : prefs.getSavedIdentifier();
        editId.setText(savedId);

        String savedPass = editLoginPassword.getText() != null && !editLoginPassword.getText().toString().isEmpty()
            ? editLoginPassword.getText().toString()
            : prefs.getSavedPassword();

        if (!savedPass.isEmpty()) {
            editSaved.setText(savedPass);
            btnCopy.setEnabled(true);
            btnCopy.setOnClickListener(v -> copyTextToClipboard(savedPass));
        } else {
            editSaved.setHint("No password saved on device");
            btnCopy.setEnabled(false);
        }

        AlertDialog dialog = new AlertDialog.Builder(this)
            .setView(view)
            .setPositiveButton("Reset Password 🔑", null)
            .setNegativeButton("Close", null)
            .create();

        dialog.setOnShowListener(dlg -> {
            Button pos = dialog.getButton(AlertDialog.BUTTON_POSITIVE);
            pos.setOnClickListener(v -> {
                String id = editId.getText().toString().trim();
                String cur = editCur.getText() != null ? editCur.getText().toString() : "";
                String nw = editNew.getText() != null ? editNew.getText().toString().trim() : "";
                String cf = editConfirm.getText() != null ? editConfirm.getText().toString().trim() : "";

                if (id.isEmpty() || cur.isEmpty()) {
                    Toast.makeText(this, "Enter username/email and current password.", Toast.LENGTH_SHORT).show();
                    return;
                }
                if (nw.length() < 4) {
                    Toast.makeText(this, "New password must be at least 4 characters.", Toast.LENGTH_SHORT).show();
                    return;
                }
                if (!nw.equals(cf)) {
                    Toast.makeText(this, "Passwords do not match.", Toast.LENGTH_SHORT).show();
                    return;
                }

                pos.setEnabled(false);
                apiClient.selfResetPassword(id, cur, nw, new Models.ApiCallback<Models.ActionResult>() {
                    @Override
                    public void onSuccess(Models.ActionResult res) {
                        prefs.saveCredentials(id, nw, chkRememberCredentials.isChecked());
                        editLoginEmail.setText(id);
                        editLoginPassword.setText(nw);
                        Toast.makeText(MainActivity.this, "✓ " + res.message, Toast.LENGTH_LONG).show();
                        dialog.dismiss();
                    }

                    @Override
                    public void onError(String error) {
                        pos.setEnabled(true);
                        Toast.makeText(MainActivity.this, error, Toast.LENGTH_LONG).show();
                    }
                });
            });
        });

        dialog.show();
    }

    private void copyTextToClipboard(String text) {
        if (text == null || text.isEmpty()) return;
        ClipboardManager clipboard = (ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE);
        if (clipboard != null) {
            clipboard.setPrimaryClip(ClipData.newPlainText("Punnya Password", text));
            Toast.makeText(this, "📋 Password copied to clipboard", Toast.LENGTH_SHORT).show();
        }
    }

    private void showSettingsDialog() {
        View dialogView = LayoutInflater.from(this).inflate(R.layout.dialog_settings, null);
        EditText editWifi = dialogView.findViewById(R.id.editSettingsWifi);
        EditText editLat = dialogView.findViewById(R.id.editSettingsLat);
        EditText editLng = dialogView.findViewById(R.id.editSettingsLng);
        EditText editRadius = dialogView.findViewById(R.id.editSettingsRadius);
        Button btnUseGps = dialogView.findViewById(R.id.btnUseCurrentGps);
        SwitchMaterial switchStrict = dialogView.findViewById(R.id.switchStrictPresence);
        EditText editApiUrl = dialogView.findViewById(R.id.editSettingsApiUrl);

        editWifi.setText(prefs.getOfficeWifiSsids());
        editLat.setText(String.valueOf(prefs.getOfficeLatitude()));
        editLng.setText(String.valueOf(prefs.getOfficeLongitude()));
        editRadius.setText(String.valueOf(prefs.getOfficeRadiusMeters()));
        switchStrict.setChecked(prefs.isStrictOfficePresenceRequired());
        editApiUrl.setText(prefs.getApiUrl());

        btnUseGps.setOnClickListener(v -> {
            Location loc = detector.getLastValidLocation();
            if (loc == null) loc = detector.getLastKnownLocation();
            if (loc != null) {
                editLat.setText(String.format(Locale.US, "%.6f", loc.getLatitude()));
                editLng.setText(String.format(Locale.US, "%.6f", loc.getLongitude()));
                Toast.makeText(this, "📍 Filled current GPS coordinates", Toast.LENGTH_SHORT).show();
            } else {
                Toast.makeText(this, "GPS lock unavailable. Enable Location Services.", Toast.LENGTH_SHORT).show();
            }
        });

        new AlertDialog.Builder(this)
            .setView(dialogView)
            .setPositiveButton("Save Settings", (d, w) -> {
                String ssids = editWifi.getText().toString().trim();
                String latStr = editLat.getText().toString().trim();
                String lngStr = editLng.getText().toString().trim();
                String radStr = editRadius.getText().toString().trim();
                String apiUrl = editApiUrl.getText().toString().trim();

                if (!ssids.isEmpty()) prefs.setOfficeWifiSsids(ssids);
                try { if (!latStr.isEmpty()) prefs.setOfficeLatitude(Double.parseDouble(latStr)); } catch (Exception ignored) { }
                try { if (!lngStr.isEmpty()) prefs.setOfficeLongitude(Double.parseDouble(lngStr)); } catch (Exception ignored) { }
                try { if (!radStr.isEmpty()) prefs.setOfficeRadiusMeters(Integer.parseInt(radStr)); } catch (Exception ignored) { }
                prefs.setStrictOfficePresenceRequired(switchStrict.isChecked());

                if (!apiUrl.isEmpty()) {
                    prefs.setApiUrl(apiUrl);
                    apiClient = new ApiClient(apiUrl);
                }
                detector.checkCurrentStatus();
                updatePresenceGateSummary();
                Toast.makeText(this, "Settings saved", Toast.LENGTH_SHORT).show();
            })
            .setNegativeButton("Cancel", null)
            .show();
    }

    private void updatePresenceGateSummary() {
        if (detector.isMockLocationDetected()) {
            txtPresenceGateSummary.setText("⛔ Mock GPS detected — Clock-In blocked until disabled");
            txtPresenceGateSummary.setTextColor(ContextCompat.getColor(this, R.color.status_red));
            return;
        }
        if (prefs.isRemoteWorkMode()) {
            txtPresenceGateSummary.setText("✓ Remote / WFH Mode (" + prefs.getWorkMode() + ") — Office Wi-Fi & Geo-Fence waived");
            txtPresenceGateSummary.setTextColor(ContextCompat.getColor(this, R.color.status_green));
            return;
        }
        if (detector.isOfficeWifiConnected() || detector.isInsideOfficeGeofence()) {
            txtPresenceGateSummary.setText("✓ Physical Office Presence Verified — Ready to Clock In");
            txtPresenceGateSummary.setTextColor(ContextCompat.getColor(this, R.color.status_green));
        } else if (prefs.isStrictOfficePresenceRequired()) {
            txtPresenceGateSummary.setText("⚠ Connect to Office Wi-Fi or enter Clinic Geo-Fence (" + prefs.getOfficeRadiusMeters() + "m) to Clock In");
            txtPresenceGateSummary.setTextColor(ContextCompat.getColor(this, R.color.status_amber));
        } else {
            txtPresenceGateSummary.setText("ℹ Strict Office Gate disabled in Settings — Mobile Clock-In allowed");
            txtPresenceGateSummary.setTextColor(ContextCompat.getColor(this, R.color.accent));
        }
    }

    // --- WifiAndLocationDetector.DetectionListener Callbacks ---

    @Override
    public void onWifiStatusChanged(String ssid, String bssid, boolean isOfficeWifi, boolean needsLocationForSsid) {
        if (isOfficeWifi) {
            viewWifiDot.setBackgroundTintList(ContextCompat.getColorStateList(this, R.color.status_green));
            String bssidNote = bssid != null && !bssid.isEmpty() ? " [" + bssid + "]" : "";
            txtWifiStatus.setText("Wi-Fi: " + ssid + " (Office Network ✓)" + bssidNote);
            txtWifiStatus.setTextColor(ContextCompat.getColor(this, R.color.status_green));
        } else if (needsLocationForSsid) {
            viewWifiDot.setBackgroundTintList(ContextCompat.getColorStateList(this, R.color.status_amber));
            txtWifiStatus.setText("Wi-Fi: Enable GPS/Location to read Office SSID");
            txtWifiStatus.setTextColor(ContextCompat.getColor(this, R.color.status_amber));
        } else {
            viewWifiDot.setBackgroundTintList(ContextCompat.getColorStateList(this, R.color.status_amber));
            txtWifiStatus.setText("Wi-Fi: " + ssid + " (Non-Office)");
            txtWifiStatus.setTextColor(ContextCompat.getColor(this, R.color.text_primary));
        }
        updatePresenceGateSummary();
    }

    @Override
    public void onLocationUpdated(Location location, double distanceMeters, boolean insideGeofence, boolean isMockDetected) {
        if (isMockDetected) {
            viewLocationDot.setBackgroundTintList(ContextCompat.getColorStateList(this, R.color.status_red));
            txtLocationStatus.setText("Location: Mock / Fake GPS Detected (Blocked)");
            txtLocationStatus.setTextColor(ContextCompat.getColor(this, R.color.status_red));
        } else if (insideGeofence) {
            viewLocationDot.setBackgroundTintList(ContextCompat.getColorStateList(this, R.color.status_green));
            txtLocationStatus.setText(String.format(Locale.getDefault(), "Location: Inside Office (~%.0fm)", distanceMeters));
            txtLocationStatus.setTextColor(ContextCompat.getColor(this, R.color.status_green));
        } else {
            viewLocationDot.setBackgroundTintList(ContextCompat.getColorStateList(this, R.color.status_amber));
            txtLocationStatus.setText(String.format(Locale.getDefault(), "Location: Outside Perimeter (~%.0fm away)", distanceMeters));
            txtLocationStatus.setTextColor(ContextCompat.getColor(this, R.color.text_secondary));
        }
        updatePresenceGateSummary();
    }

    @Override
    public void onOfficeWifiAutoClockInTriggered(String ssid) {
        if (!isClockedIn && !isClockActionInFlight && prefs.isLoggedIn() && prefs.isAutoClockInEnabled() && !detector.isMockLocationDetected()) {
            performClockIn(true);
        }
    }
}
