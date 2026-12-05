namespace Ruri.RipperHook.AzureNihilEngine;

internal static class BooleanCurve
{
    private const double Threshold = 0.001;
    private const int Bisections = 80;

    public static (float[] Times, float[] Values) Flips(IReadOnlyList<float> times, IReadOnlyList<float> values, IReadOnlyList<float> inSlopes, IReadOnlyList<float> outSlopes)
    {
        List<float> flipTimes = [times[0]];
        List<float> flipValues = [Truth(values[0])];
        bool state = Truth(values[0]) > 0f;
        for (int index = 0; index + 1 < times.Count; index++)
        {
            double start = times[index];
            double span = times[index + 1] - start;
            bool constant = span <= 0.0 || float.IsInfinity(outSlopes[index]) || float.IsInfinity(inSlopes[index + 1]);
            if (constant)
            {
                Switch(flipTimes, flipValues, ref state, times[index], Truth(values[index]) > 0f);
                continue;
            }
            double first = values[index];
            double second = values[index + 1];
            double startSlope = outSlopes[index] * span;
            double endSlope = inSlopes[index + 1] * span;
            double cubic = 2.0 * first - 2.0 * second + startSlope + endSlope;
            double quadratic = -3.0 * first + 3.0 * second - 2.0 * startSlope - endSlope;
            List<double> boundaries = [0.0];
            boundaries.AddRange(Roots(cubic, quadratic, startSlope, first - Threshold).Concat(Roots(cubic, quadratic, startSlope, first + Threshold)).Order());
            boundaries.Add(1.0);
            for (int piece = 0; piece + 1 < boundaries.Count; piece++)
            {
                double middle = (boundaries[piece] + boundaries[piece + 1]) * 0.5;
                bool inside = Math.Abs(((cubic * middle + quadratic) * middle + startSlope) * middle + first) > Threshold;
                Switch(flipTimes, flipValues, ref state, (float)(start + boundaries[piece] * span), inside);
            }
        }
        Switch(flipTimes, flipValues, ref state, times[^1], Truth(values[^1]) > 0f);
        return ([.. flipTimes], [.. flipValues]);
    }

    private static float Truth(float value) => Math.Abs(value) > Threshold ? 1f : 0f;

    private static void Switch(List<float> times, List<float> values, ref bool state, float time, bool next)
    {
        if (next == state)
        {
            return;
        }
        if (time <= times[^1])
        {
            time = MathF.BitIncrement(times[^1]);
        }
        times.Add(time);
        values.Add(next ? 1f : 0f);
        state = next;
    }

    private static IEnumerable<double> Roots(double cubic, double quadratic, double linear, double constant)
    {
        List<double> breaks = [0.0];
        double a = 3.0 * cubic;
        double b = 2.0 * quadratic;
        if (Math.Abs(a) > 1e-12)
        {
            double discriminant = b * b - 4.0 * a * linear;
            if (discriminant >= 0.0)
            {
                double root = Math.Sqrt(discriminant);
                breaks.AddRange(new[] { (-b - root) / (2.0 * a), (-b + root) / (2.0 * a) }.Where(static point => point > 0.0 && point < 1.0).Order());
            }
        }
        else if (Math.Abs(b) > 1e-12)
        {
            double point = -linear / b;
            if (point > 0.0 && point < 1.0)
            {
                breaks.Add(point);
            }
        }
        breaks.Add(1.0);
        for (int piece = 0; piece + 1 < breaks.Count; piece++)
        {
            double low = breaks[piece];
            double high = breaks[piece + 1];
            double lowValue = Evaluate(cubic, quadratic, linear, constant, low);
            double highValue = Evaluate(cubic, quadratic, linear, constant, high);
            if (lowValue == 0.0 || highValue == 0.0 || (lowValue < 0.0) == (highValue < 0.0))
            {
                continue;
            }
            for (int step = 0; step < Bisections; step++)
            {
                double middle = (low + high) * 0.5;
                if ((Evaluate(cubic, quadratic, linear, constant, middle) < 0.0) == (lowValue < 0.0))
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }
            yield return (low + high) * 0.5;
        }
    }

    private static double Evaluate(double cubic, double quadratic, double linear, double constant, double u) => ((cubic * u + quadratic) * u + linear) * u + constant;
}
