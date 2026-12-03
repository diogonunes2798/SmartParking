namespace Parking.Simulator.Realism;

/// <summary>How close a measured curve is to a defined one: Pearson correlation and mean absolute deviation.</summary>
internal static class CurveFit
{
    public static (double Correlation, double MeanAbsoluteDeviation) Compare(IReadOnlyList<double> measured, IReadOnlyList<double> target)
    {
        ArgumentNullException.ThrowIfNull(measured);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfNotEqual(measured.Count, target.Count);
        ArgumentOutOfRangeException.ThrowIfLessThan(measured.Count, 2);

        var meanMeasured = measured.Average();
        var meanTarget = target.Average();
        double covariance = 0, varianceMeasured = 0, varianceTarget = 0, deviation = 0;
        for (var i = 0; i < measured.Count; i++)
        {
            var m = measured[i] - meanMeasured;
            var t = target[i] - meanTarget;
            covariance += m * t;
            varianceMeasured += m * m;
            varianceTarget += t * t;
            deviation += Math.Abs(measured[i] - target[i]);
        }

        var spread = Math.Sqrt(varianceMeasured * varianceTarget);
        return (spread == 0 ? 0 : covariance / spread, deviation / measured.Count);
    }
}
