using System.Globalization;

namespace ANCADLandscape.Core
{
    /// <summary>
    /// Точка профиля: пикет (горизонтальное проложение от начала трассы) и отметка поверхности Z в этой точке.
    /// </summary>
    public struct ProfilePoint
    {
        public ProfilePoint(double distance, double elevation)
        {
            Distance = distance;
            Elevation = elevation;
        }

        /// <summary>Пикет — расстояние от начальной вершины трассы, измеренное по её 2D-проекции на плоскость XY.</summary>
        public double Distance { get; }

        /// <summary>Абсолютная отметка поверхности Z в точке трассы.</summary>
        public double Elevation { get; }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "(ПК {0}; Z {1})", Distance, Elevation);
        }
    }
}
