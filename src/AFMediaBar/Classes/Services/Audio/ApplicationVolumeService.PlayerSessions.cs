using System.Runtime.InteropServices;

namespace AFMediaBar.Classes.Services.Audio;

public sealed partial class ApplicationVolumeService
{
    // Only the capture thread owns these references. A session may end before
    // the full device list is refreshed, so check its state before reuse.
    internal sealed class PlayerSessions : IDisposable
    {
        private readonly List<IAudioSessionControl2> _sessions = [];
        internal uint ProcessId { get; private set; }

        internal void Add(uint pid, object volume)
        {
            // The enumeration releases its own RCW as soon as the visitor returns.
            // Keep an independent one so neither reader can invalidate the other.
            nint unknown = Marshal.GetIUnknownForObject(volume);
            try
            {
                var copy = Marshal.GetUniqueObjectForIUnknown(unknown);
                if (copy is IAudioSessionControl2 session)
                {
                    _sessions.Add(session);
                    ProcessId = pid;
                }
                else Release(copy);
            }
            finally { Marshal.Release(unknown); }
        }

        private static bool IsPlaying(IAudioSessionControl2 session)
        {
            var volume = (ISimpleAudioVolume)session;
            return session.GetState(out var state) == 0 && state == AudioSessionState.Active &&
                   volume.GetMute(out bool muted) == 0 && !muted &&
                   volume.GetMasterVolume(out float gain) == 0 && gain > 0;
        }

        internal bool IsPlaying() => _sessions.Exists(IsPlaying);

        // Session meters only. Never query an endpoint meter, which would
        // include games, notifications and every other player's output.
        internal float Peak()
        {
            float peak = 0;
            foreach (var session in _sessions)
            {
                if ((_sessions.Count == 1 || IsPlaying(session)) &&
                    session is IAudioMeterInformation meter && meter.GetPeakValue(out float value) == 0 &&
                    float.IsFinite(value)) peak = Math.Max(peak, value);
            }
            return Math.Min(1, peak);
        }

        public void Dispose()
        {
            foreach (var session in _sessions) Release(session);
            _sessions.Clear();
        }
    }

    // false = volume controls busy. null on success means no unique audible player.
    internal bool TryOpenPlayerSessions(string source, out PlayerSessions? sessions)
    {
        sessions = null;
        if (!Monitor.TryEnter(_gate)) return false;
        var candidate = new PlayerSessions();
        try
        {
            var names = _processResolver.ResolveProcessNames(source);
            uint? match = null;
            ForEachSession((pid, name, _, _, _, state, gain, muted, volume) =>
            {
                if (state != AudioSessionState.Active || muted || gain <= 0) return;
                match = MergePlayerProcess(match, pid, name, names);
                if (match != pid || pid == 0) return;
                // AUDCLNT_S_NO_SINGLE_PROCESS is a success code, but a shared
                // session cannot supply an isolated meter for this player.
                if (((IAudioSessionControl2)volume).GetProcessId(out _) != 0) match = 0;
                else candidate.Add(pid, volume);
            });
            if (match is > 0 && candidate.ProcessId == match) sessions = candidate;
            return true;
        }
        finally
        {
            Monitor.Exit(_gate);
            if (sessions is null) candidate.Dispose();
        }
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
    }
}
