using System;
using System.Collections.Generic;

namespace ANCADLandscape.Core
{
    /// <summary>
    /// Результат расчёта профиля высот по трассе. Не зависит от API AutoCAD.
    /// </summary>
    public sealed class ProfileResult
    {
        public ProfileResult(
            double totalLength,
            IReadOnlyList<IReadOnlyList<ProfilePoint>> segments,
            int stationCount,
            int stationsOutsideSurface,
            int triangleCount,
            int degenerateTriangleCount)
        {
            if (segments == null)
            {
                throw new ArgumentNullException(nameof(segments));
            }

            TotalLength = totalLength;
            Segments = segments;
            StationCount = stationCount;
            StationsOutsideSurface = stationsOutsideSurface;
            TriangleCount = triangleCount;
            DegenerateTriangleCount = degenerateTriangleCount;

            double min = double.PositiveInfinity;
            double max = double.NegativeInfinity;
            int pointCount = 0;
            double coveredLength = 0.0;
            foreach (IReadOnlyList<ProfilePoint> segment in segments)
            {
                foreach (ProfilePoint point in segment)
                {
                    min = Math.Min(min, point.Elevation);
                    max = Math.Max(max, point.Elevation);
                    pointCount++;
                }

                if (segment.Count > 1)
                {
                    coveredLength += segment[segment.Count - 1].Distance - segment[0].Distance;
                }
            }

            PointCount = pointCount;
            CoveredLength = coveredLength;
            MinElevation = pointCount > 0 ? min : double.NaN;
            MaxElevation = pointCount > 0 ? max : double.NaN;
            // Условный горизонт — минимальная отметка, округлённая вниз до целого.
            Datum = pointCount > 0 ? Math.Floor(min) : double.NaN;
        }

        /// <summary>Общая длина трассы в плане (2D-проекция на XY).</summary>
        public double TotalLength { get; }

        /// <summary>
        /// Непрерывные участки профиля (отдельные полилинии). Несколько участков получается, если трасса
        /// выходит за пределы граней поверхности (вырезы, отброшенные длинные рёбра, край облака точек):
        /// края разрыва не соединяются ложной прямой. Каждый участок содержит не менее двух точек,
        /// точки упорядочены по возрастанию пикета.
        /// </summary>
        public IReadOnlyList<IReadOnlyList<ProfilePoint>> Segments { get; }

        /// <summary>Количество характерных пикетов (вершины трассы и пересечения с рёбрами треугольников).</summary>
        public int StationCount { get; }

        /// <summary>Количество пикетов, оказавшихся вне граней поверхности (или изолированных точек касания).</summary>
        public int StationsOutsideSurface { get; }

        /// <summary>Количество треугольников поверхности, попавших в габарит трассы и участвовавших в расчёте.</summary>
        public int TriangleCount { get; }

        /// <summary>Количество отброшенных граней, вырожденных в плане (вертикальные или нулевой площади).</summary>
        public int DegenerateTriangleCount { get; }

        /// <summary>Общее количество точек во всех участках профиля.</summary>
        public int PointCount { get; }

        /// <summary>Суммарная длина участков трассы, проходящих по поверхности.</summary>
        public double CoveredLength { get; }

        /// <summary>Минимальная отметка Z на профиле.</summary>
        public double MinElevation { get; }

        /// <summary>Максимальная отметка Z на профиле.</summary>
        public double MaxElevation { get; }

        /// <summary>Перепад высот на профиле (максимальная отметка минус минимальная).</summary>
        public double ElevationRange
        {
            get { return MaxElevation - MinElevation; }
        }

        /// <summary>Условный горизонт: <c>Math.Floor(MinElevation)</c>.</summary>
        public double Datum { get; }
    }
}
