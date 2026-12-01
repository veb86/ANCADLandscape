using System.Globalization;

namespace ANCADLandscape.Core
{
    /// <summary>
    /// Точка в плане (X, Y) — вершина трассы профиля или точка локальной системы координат графика.
    /// Не зависит от API AutoCAD, поэтому может использоваться и тестироваться отдельно.
    /// </summary>
    public struct PlanPoint
    {
        public PlanPoint(double x, double y)
        {
            X = x;
            Y = y;
        }

        /// <summary>Координата X.</summary>
        public double X { get; }

        /// <summary>Координата Y.</summary>
        public double Y { get; }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "({0}; {1})", X, Y);
        }
    }
}
