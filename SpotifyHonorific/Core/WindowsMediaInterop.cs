using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace SpotifyHonorific.Core;

// Raw vtable calls into Windows.Media.Control: CsWinRT registers a process-wide ComWrappers instance, which fails after a plugin reload.
// Every object is checked with QueryInterface against its exact interface id before a slot is called, so a mismatch is an exception, never a crash.
internal static class WindowsMediaInterop
{
    private const int PlaybackStatusPlaying = 4;

    private const string ManagerClass = "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager";

    private static readonly Guid ManagerStaticsIid = new("2050c4ee-11a0-57de-aed7-c97c70338245");
    private static readonly Guid ManagerIid = new("cace8eac-e86e-504a-ab31-5ff8ff1bce49");
    private static readonly Guid SessionIid = new("7148c835-9b14-5ae2-ab85-dc9b1c14e1a8");
    private static readonly Guid MediaPropertiesIid = new("68856cf6-adb4-54b2-ac16-05837907acb6");
    private static readonly Guid TimelinePropertiesIid = new("ede34136-6f25-588d-8ecf-ea5b6735aaa5");
    private static readonly Guid PlaybackInfoIid = new("94b4b6cf-e8ba-51ad-87a7-c10ade106127");
    private static readonly Guid SessionVectorViewIid = new("9b2672da-5088-5a1d-acd9-a3fc5ef1cfa4");
    private static readonly Guid ManagerAsyncOperationIid = new("3eec115e-7346-5c27-8c5f-da78514a277b");
    private static readonly Guid MediaPropertiesAsyncOperationIid = new("b185e6f3-e0d8-51cb-913f-c98d48c93c46");
    private static readonly Guid AsyncInfoIid = new("00000036-0000-0000-c000-000000000046");

    // Slots from C:\Windows\System32\WinMetadata\Windows.Media.winmd; 0-5 are IUnknown and IInspectable.
    private const int StaticsRequestAsync = 6;
    private const int ManagerGetSessions = 7;
    private const int VectorViewGetAt = 6;
    private const int VectorViewSize = 7;
    private const int SessionSourceAppUserModelId = 6;
    private const int SessionTryGetMediaPropertiesAsync = 7;
    private const int SessionGetTimelineProperties = 8;
    private const int SessionGetPlaybackInfo = 9;
    private const int MediaTitle = 6;
    private const int MediaAlbumArtist = 8;
    private const int MediaArtist = 9;
    private const int MediaAlbumTitle = 10;
    private const int MediaTrackNumber = 11;
    private const int PlaybackInfoStatus = 7;
    private const int TimelineEndTime = 7;
    private const int TimelinePosition = 10;
    private const int TimelineLastUpdatedTime = 11;
    private const int AsyncInfoStatus = 7;
    private const int AsyncOperationGetResults = 8;

    private const int AsyncStarted = 0;
    private const int AsyncCompleted = 1;
    private const int AsyncPollDelayMs = 5;
    private const int AsyncTimeoutMs = 2000;

    public static async Task<IntPtr> RequestManagerAsync()
    {
        var factory = Native.GetActivationFactory(ManagerClass, ManagerStaticsIid);
        try
        {
            var operation = Native.GetPointer(factory, StaticsRequestAsync);
            return await WaitForResultAsync(operation, ManagerAsyncOperationIid, ManagerIid).ConfigureAwait(false);
        }
        finally
        {
            Marshal.Release(factory);
        }
    }

    // Null when a playing session could not be read, so a timeout holds the title instead of clearing it.
    public static async Task<MediaReadResult?> ReadAsync(
        IntPtr manager, Func<IReadOnlyList<MediaSession>, IEnumerable<int>> candidates, Func<MediaTrack, bool> accept)
    {
        var view = As(Native.GetPointer(As(manager, ManagerIid, releaseSource: false), ManagerGetSessions, releaseObject: true), SessionVectorViewIid);
        try
        {
            var sessions = new List<MediaSession>();
            var count = Native.GetUInt32(view, VectorViewSize);
            for (uint i = 0; i < count; i++)
            {
                var session = As(Native.GetAt(view, VectorViewGetAt, i), SessionIid);
                try
                {
                    sessions.Add(new MediaSession(Native.GetString(session, SessionSourceAppUserModelId), IsPlaying(session)));
                }
                catch (Exception e)
                {
                    // Kept as a stopped entry so the indexes still match the session list.
                    sessions.Add(new MediaSession(string.Empty, IsPlaying: false));
                    if (Diagnostics.Enabled) Diagnostics.Event($"windows media session {i} unreadable: {e.Message}");
                }
                finally
                {
                    Marshal.Release(session);
                }
            }

            var unreadable = false;
            foreach (var index in candidates(sessions))
            {
                if (index < 0 || index >= sessions.Count) continue;

                var chosen = As(Native.GetAt(view, VectorViewGetAt, (uint)index), SessionIid);
                try
                {
                    var track = await ReadTrackAsync(chosen, sessions[index].AppId).ConfigureAwait(false);
                    if (accept(track)) return new MediaReadResult(sessions, track);
                }
                catch (Exception e)
                {
                    unreadable = true;
                    if (Diagnostics.Enabled) Diagnostics.Event($"windows media skipped {sessions[index].AppId}: {e.Message}");
                }
                finally
                {
                    Marshal.Release(chosen);
                }
            }

            return unreadable ? null : new MediaReadResult(sessions, null);
        }
        finally
        {
            Marshal.Release(view);
        }
    }

    private static bool IsPlaying(IntPtr session)
    {
        var info = As(Native.GetPointer(session, SessionGetPlaybackInfo), PlaybackInfoIid);
        try
        {
            return Native.GetInt32(info, PlaybackInfoStatus) == PlaybackStatusPlaying;
        }
        finally
        {
            Marshal.Release(info);
        }
    }

    // Windows media sessions give all artists as one string.
    internal static string[] SplitArtists(string artists)
        => artists.Split(", ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static async Task<MediaTrack> ReadTrackAsync(IntPtr session, string appId)
    {
        var operation = Native.GetPointer(session, SessionTryGetMediaPropertiesAsync);
        var media = await WaitForResultAsync(operation, MediaPropertiesAsyncOperationIid, MediaPropertiesIid).ConfigureAwait(false);
        try
        {
            var timeline = As(Native.GetPointer(session, SessionGetTimelineProperties), TimelinePropertiesIid);
            try
            {
                return new MediaTrack(
                    appId,
                    Native.GetString(media, MediaTitle),
                    SplitArtists(Native.GetString(media, MediaArtist)),
                    Native.GetString(media, MediaAlbumTitle),
                    TimeSpan.FromTicks(Native.GetInt64(timeline, TimelinePosition)),
                    TimeSpan.FromTicks(Native.GetInt64(timeline, TimelineEndTime)),
                    LastUpdated(Native.GetInt64(timeline, TimelineLastUpdatedTime)),
                    SplitArtists(Native.GetString(media, MediaAlbumArtist)),
                    Native.GetInt32(media, MediaTrackNumber));
            }
            finally
            {
                Marshal.Release(timeline);
            }
        }
        finally
        {
            Marshal.Release(media);
        }
    }

    // A player that never set its timeline reports 0, which would read as 1601 and pin progress at the end.
    private static DateTimeOffset LastUpdated(long fileTime)
        => fileTime > 0 ? DateTimeOffset.FromFileTime(fileTime) : DateTimeOffset.Now;

    private static async Task<IntPtr> WaitForResultAsync(IntPtr rawOperation, Guid operationIid, Guid resultIid)
    {
        var operation = As(rawOperation, operationIid);
        try
        {
            var info = As(operation, AsyncInfoIid, releaseSource: false);
            try
            {
                var deadline = Environment.TickCount64 + AsyncTimeoutMs;
                int status;
                while ((status = Native.GetInt32(info, AsyncInfoStatus)) == AsyncStarted)
                {
                    if (Environment.TickCount64 > deadline) throw new TimeoutException("Windows media request timed out");
                    await Task.Delay(AsyncPollDelayMs).ConfigureAwait(false);
                }

                if (status != AsyncCompleted) throw new InvalidOperationException($"Windows media request ended with status {status}");
                return As(Native.GetPointer(operation, AsyncOperationGetResults), resultIid);
            }
            finally
            {
                Marshal.Release(info);
            }
        }
        finally
        {
            Marshal.Release(operation);
        }
    }

    // Returns obj as the interface iid (a new reference) or throws; by default the source reference is released either way.
    private static IntPtr As(IntPtr obj, Guid iid, bool releaseSource = true)
    {
        if (obj == IntPtr.Zero) throw new InvalidOperationException("Windows media returned no object");
        var hresult = Marshal.QueryInterface(obj, in iid, out var result);
        if (releaseSource) Marshal.Release(obj);
        if (hresult < 0 || result == IntPtr.Zero) throw new InvalidOperationException($"Windows media object is not {iid} (0x{hresult:X8})");
        return result;
    }

    private static unsafe class Native
    {
        private const int RoInitMultithreaded = 1;

        [ThreadStatic] private static bool _threadInitialized;

        public static IntPtr GetActivationFactory(string className, Guid iid)
        {
            EnsureThreadInitialized();
            ThrowIfFailed(WindowsCreateString(className, className.Length, out var classId));
            try
            {
                ThrowIfFailed(RoGetActivationFactory(classId, in iid, out var factory));
                if (factory == IntPtr.Zero) throw new InvalidOperationException("Windows media is not available");
                return factory;
            }
            finally
            {
                WindowsDeleteString(classId);
            }
        }

        public static IntPtr GetPointer(IntPtr obj, int slot, bool releaseObject = false)
        {
            try
            {
                IntPtr result;
                ThrowIfFailed(((delegate* unmanaged<IntPtr, IntPtr*, int>)Slot(obj, slot))(obj, &result));
                return result;
            }
            finally
            {
                if (releaseObject) Marshal.Release(obj);
            }
        }

        public static IntPtr GetAt(IntPtr view, int slot, uint index)
        {
            IntPtr result;
            ThrowIfFailed(((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)Slot(view, slot))(view, index, &result));
            return result;
        }

        public static int GetInt32(IntPtr obj, int slot)
        {
            int result;
            ThrowIfFailed(((delegate* unmanaged<IntPtr, int*, int>)Slot(obj, slot))(obj, &result));
            return result;
        }

        public static uint GetUInt32(IntPtr obj, int slot)
        {
            uint result;
            ThrowIfFailed(((delegate* unmanaged<IntPtr, uint*, int>)Slot(obj, slot))(obj, &result));
            return result;
        }

        public static long GetInt64(IntPtr obj, int slot)
        {
            long result;
            ThrowIfFailed(((delegate* unmanaged<IntPtr, long*, int>)Slot(obj, slot))(obj, &result));
            return result;
        }

        public static string GetString(IntPtr obj, int slot)
        {
            var hstring = GetPointer(obj, slot);
            try
            {
                uint length;
                var buffer = WindowsGetStringRawBuffer(hstring, &length);
                return buffer == null ? string.Empty : new string(buffer, 0, (int)length);
            }
            finally
            {
                WindowsDeleteString(hstring);
            }
        }

        private static void* Slot(IntPtr obj, int slot)
        {
            if (obj == IntPtr.Zero) throw new InvalidOperationException("Windows media object is null");
            EnsureThreadInitialized();
            return (*(void***)obj)[slot];
        }

        // Thread pool threads may have no COM apartment; an initialized thread returns S_FALSE or RPC_E_CHANGED_MODE, both harmless.
        private static void EnsureThreadInitialized()
        {
            if (_threadInitialized) return;
            RoInitialize(RoInitMultithreaded);
            _threadInitialized = true;
        }

        private static void ThrowIfFailed(int hresult) => Marshal.ThrowExceptionForHR(hresult);

        [DllImport("combase.dll")]
        private static extern int RoInitialize(int initType);

        [DllImport("combase.dll")]
        private static extern int RoGetActivationFactory(IntPtr activatableClassId, in Guid iid, out IntPtr factory);

        [DllImport("combase.dll", CharSet = CharSet.Unicode)]
        private static extern int WindowsCreateString(string source, int length, out IntPtr hstring);

        [DllImport("combase.dll")]
        private static extern int WindowsDeleteString(IntPtr hstring);

        [DllImport("combase.dll")]
        private static extern char* WindowsGetStringRawBuffer(IntPtr hstring, uint* length);
    }
}
