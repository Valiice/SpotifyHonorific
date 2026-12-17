using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace SpotifyHonorific.Core;

public sealed class WindowsMediaReader : IMediaReader
{
    private const int MaxSetupFailures = 3;
    private static readonly TimeSpan RetryAfterFailures = TimeSpan.FromMinutes(1);
    private const string UnavailableText = "Windows media sessions are not responding, so this mode cannot see any player right now. It tries again in a minute.";

    private readonly object _managerLock = new();
    private IntPtr _manager;
    private bool _disposed;
    private int _setupFailures;
    private DateTime _retryAt;

    public string? UnavailableReason => DateTime.UtcNow < _retryAt ? UnavailableText : null;

    public async Task<MediaReadResult?> ReadAsync(Func<IReadOnlyList<MediaSession>, IEnumerable<int>> candidates, Func<MediaTrack, bool> accept)
    {
        if (UnavailableReason != null) return null;

        var manager = await AcquireManagerAsync().ConfigureAwait(false);
        if (manager == IntPtr.Zero) return null;

        try
        {
            return await WindowsMediaInterop.ReadAsync(manager, candidates, accept).ConfigureAwait(false);
        }
        catch
        {
            DropManager(manager);
            throw;
        }
        finally
        {
            Marshal.Release(manager);
        }
    }

    private async Task<IntPtr> AcquireManagerAsync()
    {
        lock (_managerLock)
        {
            if (_disposed) return IntPtr.Zero;
            if (_manager != IntPtr.Zero)
            {
                Marshal.AddRef(_manager);
                return _manager;
            }
        }

        IntPtr created;
        try
        {
            created = await WindowsMediaInterop.RequestManagerAsync().ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            var failures = RecordSetupFailure();
            if (Diagnostics.Enabled) Diagnostics.Event($"windows media setup timed out ({failures}/{MaxSetupFailures})");
            return IntPtr.Zero;
        }
        catch (Exception e)
        {
            var failures = RecordSetupFailure();
            Diagnostics.Error(e, $"windows media setup failed ({failures}/{MaxSetupFailures})");
            return IntPtr.Zero;
        }

        lock (_managerLock)
        {
            if (_disposed)
            {
                Marshal.Release(created);
                return IntPtr.Zero;
            }

            if (_manager == IntPtr.Zero) _manager = created;
            else Marshal.Release(created);

            _setupFailures = 0;

            Marshal.AddRef(_manager);
            return _manager;
        }
    }

    private int RecordSetupFailure()
    {
        var failures = ++_setupFailures;
        if (failures < MaxSetupFailures) return failures;

        _setupFailures = 0;
        _retryAt = DateTime.UtcNow + RetryAfterFailures;
        return failures;
    }

    private void DropManager(IntPtr manager)
    {
        lock (_managerLock)
        {
            if (_manager != manager) return;
            Marshal.Release(_manager);
            _manager = IntPtr.Zero;
        }
    }

    public void Dispose()
    {
        lock (_managerLock)
        {
            _disposed = true;
            if (_manager == IntPtr.Zero) return;
            Marshal.Release(_manager);
            _manager = IntPtr.Zero;
        }
    }
}
