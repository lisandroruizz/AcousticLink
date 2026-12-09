namespace AcousticLink.App.Signals;

// Comparte Box–Muller con Comparación. Cada consumidor decide cómo ajustar el nivel.
internal sealed class GaussianNoise(Func<double> nextDouble, double scale = 1)
{
    private double spare;
    private bool hasSpare;

    public double Next()
    {
        if (hasSpare)
        {
            hasSpare = false;
            return spare;
        }

        double radius = Math.Sqrt(-2 * Math.Log(Math.Max(double.Epsilon, nextDouble()))) * scale;
        double angle = 2 * Math.PI * nextDouble();
        spare = radius * Math.Sin(angle);
        hasSpare = true;
        return radius * Math.Cos(angle);
    }
}
