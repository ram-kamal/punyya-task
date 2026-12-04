using Microsoft.AspNetCore.SignalR.Client;
using PHF.Core.DTOs;

namespace PHF.Client.Core.Realtime;

public class InfiniteRetryPolicy : IRetryPolicy
{
    public TimeSpan? NextRetryDelay(RetryContext retryContext)
    {
        var count = retryContext.PreviousRetryCount;
        if (count == 0) return TimeSpan.Zero;
        if (count < 3) return TimeSpan.FromSeconds(2);
        if (count < 6) return TimeSpan.FromSeconds(5);
        if (count < 10) return TimeSpan.FromSeconds(10);
        return TimeSpan.FromSeconds(15);
    }
}

public class RealtimeClient : IAsyncDisposable, IDisposable
{
    private HubConnection? _hubConnection;
    private string _hubUrl;
    private Func<string?>? _tokenProvider;
    private bool _isDisposed = false;
    private string? _lastStationId;
    private string? _lastUserId;
    private int _isReconnectLoopRunning = 0;

    public event Action<TaskResponseDto>? OnTaskAssigned;
    public event Action<Guid, string, string?>? OnTaskStatusChanged;
    public event Action<LiveWorkstationEventDto>? OnWorkstationEventReceived;
    public event Action<LiveWorkstationEventDto>? OnLeaveUpdated;
    public event Action<bool>? OnConnectionStateChanged;

    public bool IsConnected => _hubConnection?.State == HubConnectionState.Connected;

    public const string DefaultBaseUrl = "https://punnya-api.onrender.com";

    public RealtimeClient(string? baseUrl = null, Func<string?>? tokenProvider = null)
    {
        var resolved = !string.IsNullOrWhiteSpace(baseUrl) 
            ? baseUrl.TrimEnd('/') 
            : (Environment.GetEnvironmentVariable("PHF_API_URL") ?? DefaultBaseUrl).TrimEnd('/');
        _hubUrl = $"{resolved}/hubs/workstation";
        _tokenProvider = tokenProvider;
    }

    public void SetBaseUrl(string baseUrl)
    {
        _hubUrl = $"{baseUrl.TrimEnd('/')}/hubs/workstation";
    }

    public void SetTokenProvider(Func<string?> tokenProvider)
    {
        _tokenProvider = tokenProvider;
    }

    public async Task StartAsync(string? stationId = null, string? userId = null, CancellationToken ct = default)
    {
        _lastStationId = stationId ?? _lastStationId;
        _lastUserId = userId ?? _lastUserId;

        if (_hubConnection != null)
        {
            await StopAsync();
        }

        _hubConnection = new HubConnectionBuilder()
            .WithUrl(_hubUrl, options =>
            {
                options.AccessTokenProvider = () => Task.FromResult(_tokenProvider?.Invoke());
            })
            .WithAutomaticReconnect(new InfiniteRetryPolicy())
            .Build();

        _hubConnection.On<TaskResponseDto>("TaskAssigned", task =>
        {
            OnTaskAssigned?.Invoke(task);
        });

        _hubConnection.On<TaskResponseDto>("TaskUpdated", task =>
        {
            OnTaskAssigned?.Invoke(task);
        });

        _hubConnection.On<TaskStatusUpdatePayload>("TaskStatusChanged", update =>
        {
            if (update != null)
            {
                OnTaskStatusChanged?.Invoke(update.TaskId, update.NewStatus, update.DeliverableUrl);
            }
        });

        _hubConnection.On<LiveWorkstationEventDto>("WorkstationEventReceived", evt =>
        {
            OnWorkstationEventReceived?.Invoke(evt);
        });

        _hubConnection.On<LiveWorkstationEventDto>("LeaveUpdated", evt =>
        {
            OnLeaveUpdated?.Invoke(evt);
        });

        var connection = _hubConnection;

        connection.Reconnecting += ex =>
        {
            OnConnectionStateChanged?.Invoke(false);
            return Task.CompletedTask;
        };

        connection.Reconnected += async connId =>
        {
            OnConnectionStateChanged?.Invoke(true);
            await RejoinGroupsAndRefreshAsync(connection);
        };

        connection.Closed += ex =>
        {
            OnConnectionStateChanged?.Invoke(false);
            if (!_isDisposed && ReferenceEquals(_hubConnection, connection))
            {
                _ = EnsureConnectedLoopAsync(connection);
            }
            return Task.CompletedTask;
        };

        try
        {
            await connection.StartAsync(ct);
            OnConnectionStateChanged?.Invoke(true);
            await JoinConfiguredGroupsAsync(connection, stationId, userId, ct);
        }
        catch
        {
            OnConnectionStateChanged?.Invoke(false);
            if (!_isDisposed && ReferenceEquals(_hubConnection, connection))
            {
                _ = EnsureConnectedLoopAsync(connection);
            }
        }
    }

    private async Task JoinConfiguredGroupsAsync(HubConnection connection, string? stationId, string? userId, CancellationToken ct = default)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(stationId))
            {
                await connection.InvokeAsync("JoinStation", stationId, ct);
            }
            if (!string.IsNullOrWhiteSpace(userId))
            {
                await connection.InvokeAsync("JoinUserGroup", userId, ct);
            }
        }
        catch { }
    }

    private async Task RejoinGroupsAndRefreshAsync(HubConnection connection)
    {
        await JoinConfiguredGroupsAsync(connection, _lastStationId, _lastUserId);
        try
        {
            OnTaskAssigned?.Invoke(null!);
        }
        catch { }
    }

    private async Task EnsureConnectedLoopAsync(HubConnection connection)
    {
        if (Interlocked.CompareExchange(ref _isReconnectLoopRunning, 1, 0) != 0)
        {
            return;
        }

        try
        {
            while (!_isDisposed && ReferenceEquals(_hubConnection, connection) && connection.State == HubConnectionState.Disconnected)
            {
                try
                {
                    await Task.Delay(5000);
                    if (_isDisposed || !ReferenceEquals(_hubConnection, connection)) break;

                    await connection.StartAsync();
                    OnConnectionStateChanged?.Invoke(true);
                    await RejoinGroupsAndRefreshAsync(connection);
                    break;
                }
                catch
                {
                    // Continue retrying until connected or disposed
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref _isReconnectLoopRunning, 0);
        }
    }

    public async Task StopAsync()
    {
        if (_hubConnection != null)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                await _hubConnection.StopAsync(cts.Token);
            }
            catch { }

            try
            {
                await _hubConnection.DisposeAsync();
            }
            catch { }

            _hubConnection = null;
            OnConnectionStateChanged?.Invoke(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _isDisposed = true;
        await StopAsync();
        GC.SuppressFinalize(this);
    }

    public void Dispose()
    {
        _isDisposed = true;
        try
        {
            Task.Run(async () => await StopAsync()).Wait(TimeSpan.FromMilliseconds(500));
        }
        catch { }
        GC.SuppressFinalize(this);
    }
}

public record TaskStatusUpdatePayload(Guid TaskId, string NewStatus, string? DeliverableUrl);
