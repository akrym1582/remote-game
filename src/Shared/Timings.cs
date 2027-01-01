// Timing samples only. Frame contents and input events must never enter telemetry.
internal sealed class Timings
{
    readonly double[] ring = new double[240];
    int next, used;
    public void Record(double milliseconds)
    {
        if (!double.IsFinite(milliseconds) || milliseconds < 0) return;
        lock (ring)
        {
            ring[next] = milliseconds;
            next = (next + 1) % ring.Length;
            if (used < ring.Length) used++;
        }
    }
    public readonly record struct Summary(int Count, double P50, double P95, double P99);
    public Summary? Snapshot()
    {
        double[] values;
        lock (ring)
        {
            if (used == 0) return null;
            values = ring[..used];
        }
        Array.Sort(values);
        double Pick(int p) => Math.Round(values[(p * values.Length - 1) / 100], 3);
        return new(values.Length, Pick(50), Pick(95), Pick(99));
    }
}
