namespace AFMediaBar.Classes.Services;

// Four normalized motion controls. No samples or spectrum arrays leave the host.
internal readonly record struct FocusPulse(double Kick, double Spark, double Energy, double Lift);

internal sealed class FocusMusicMeter
{
    private readonly KineticStageEnvelope _bands = new();
    private long _lastTick;
    private long _track = -1;
    private double _phrase, _baseline, _listened, _lift;

    internal FocusPulse Read(AudioMonitorService monitor, long trackId, string? sourceId)
    {
        if (!monitor.GetPlayerMusicBands(sourceId, out var sample))
        {
            _track = -1;
            return default;
        }
        return Advance(trackId, Environment.TickCount64, true, sample);
    }

    internal FocusPulse Advance(long trackId, long now, bool available, MusicBandSample sample)
    {
        // The page stops requesting frames while hidden, paused or in photo mode.
        // Do not replay the last downbeat when the stage comes back.
        long elapsed = now - _lastTick;
        if (_track != trackId || elapsed > 500)
        {
            _bands.Reset();
            _track = trackId;
            _phrase = _baseline = _listened = _lift = 0;
            elapsed = 33;
        }
        _lastTick = now;
        double dt = Math.Clamp(elapsed * .001, 0, .1);
        _bands.Advance(sample, available, dt);
        var sound = _bands.Current;

        // Compare a phrase with the song's own recent level. An isolated kick
        // can briefly stretch a trail but cannot sustain the faster flight.
        double rms = available && double.IsFinite(sample.Rms) ? Math.Clamp(sample.Rms, 0, 1) : 0;
        _phrase += (rms - _phrase) * (1 - Math.Exp(-dt / .68));
        if (rms >= .001 && dt > 0)
        {
            // Average the opening bars before switching to a slow reference.
            // A fade-in should not make the entire first verse sound like a lift.
            _listened += dt;
            double weight = _listened < 3 ? dt / _listened : 1 - Math.Exp(-dt / 14);
            _baseline += (rms - _baseline) * weight;
        }
        double gain = _phrase / Math.Max(.001, _baseline);
        double target = _listened < 3 ? 0 :
            Math.Clamp((gain - 1.1) / .65, 0, 1) * Math.Clamp((sound.Energy - .28) * 3, 0, 1);
        _lift += (target - _lift) * (1 - Math.Exp(-dt / (target > _lift ? .72 : 1.65)));
        return sound.AudioPresent
            ? new FocusPulse(sound.BassPulse, Math.Max(sound.TrebleSpark, .72 * sound.SnareSnap), sound.Energy, _lift)
            : default;
    }
}
