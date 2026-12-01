using System;
using System.Collections.Generic;
using System.Globalization;
using ANCADLandscape.Core;

namespace ANCADLandscape
{
    /// <summary>
    /// Отрисовка графика профиля.
    /// Эта часть класса не зависит от API AutoCAD: расчёт геометрии графика (линий профиля, осей, засечек,
    /// ординат и подписей) в локальных координатах, где (0, 0) — точка вставки графика.
    /// Создание объектов чертежа находится в файле ProfileDrawer.cs.
    /// </summary>
    public static partial class ProfileDrawer
    {
        /// <summary>Отношение размера графика к высоте текста подписей.</summary>
        public const double TextHeightRatio = 80.0;

        /// <summary>Наибольшее количество интервалов шкалы отметок на оси Y.</summary>
        public const int MaxAxisYIntervals = 10;

        /// <summary>Минимальное расстояние между подписями характерных точек в высотах текста.</summary>
        public const double LabelSpacingFactor = 1.5;

        /// <summary>Формат подписей отметок и расстояний: два знака после запятой.</summary>
        public const string NumberFormat = "0.00";

        /// <summary>
        /// Допуск совпадения пикетов: пикеты профиля округлены до 1e-4, а длина трассы — нет.
        /// </summary>
        private const double StationTolerance = 1e-4;

        /// <summary>Префикс подписи условного горизонта.</summary>
        public const string DatumPrefix = "УГ ";

        /// <summary>
        /// Рассчитывает геометрию графика профиля.
        /// X_графика = пикет; Y_графика = (Z − условный горизонт) × вертикальный масштаб.
        /// </summary>
        /// <param name="profile">Результат расчёта профиля.</param>
        /// <param name="verticalScale">Коэффициент растяжения по оси Y (больше нуля).</param>
        public static ProfileLayout CreateLayout(ProfileResult profile, double verticalScale)
        {
            if (profile == null)
            {
                throw new ArgumentNullException(nameof(profile));
            }

            if (double.IsNaN(verticalScale) || double.IsInfinity(verticalScale) || verticalScale <= 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(verticalScale), "Вертикальный масштаб должен быть больше нуля.");
            }

            if (profile.Segments.Count == 0)
            {
                throw new ProfileBuildException("Нет участков профиля для отрисовки.");
            }

            double datum = profile.Datum;
            double length = profile.TotalLength;

            // 1. Линии профиля — по одной полилинии на каждый непрерывный участок.
            var profileLines = new List<IReadOnlyList<PlanPoint>>();
            foreach (IReadOnlyList<ProfilePoint> segment in profile.Segments)
            {
                var line = new List<PlanPoint>(segment.Count);
                foreach (ProfilePoint point in segment)
                {
                    line.Add(ToGraph(point.Distance, point.Elevation, datum, verticalScale));
                }

                profileLines.Add(line);
            }

            // 2. Высота оси Y — до ближайшей целой отметки над максимумом профиля.
            double topElevation = Math.Ceiling(profile.MaxElevation);
            if (topElevation <= datum)
            {
                topElevation = datum + 1.0;
            }

            double axisTop = (topElevation - datum) * verticalScale;
            double textHeight = NiceTextHeight(Math.Max(length, axisTop) / TextHeightRatio);
            double gap = textHeight / 2.0;

            var lines = new List<ProfileLine>();
            var labels = new List<ProfileLabel>();

            // 3. Оси: X — линия условного горизонта от 0 до длины трассы, Y — в начале графика.
            lines.Add(new ProfileLine(ProfileElementKind.AxisX, new PlanPoint(0.0, 0.0), new PlanPoint(length, 0.0)));
            lines.Add(new ProfileLine(ProfileElementKind.AxisY, new PlanPoint(0.0, 0.0), new PlanPoint(0.0, axisTop)));

            // 4. Шкала отметок на оси Y; у основания — подпись условного горизонта.
            double step = AxisYStep(topElevation - datum, verticalScale, textHeight);
            int tickCount = (int)Math.Floor((topElevation - datum) / step + 1e-9);
            for (int k = 0; k <= tickCount; k++)
            {
                double elevation = datum + k * step;
                double y = (elevation - datum) * verticalScale;
                lines.Add(new ProfileLine(ProfileElementKind.AxisYTick, new PlanPoint(-gap, y), new PlanPoint(0.0, y)));
                if (k == 0)
                {
                    labels.Add(new ProfileLabel(
                        ProfileElementKind.DatumLabel,
                        DatumPrefix + FormatNumber(datum),
                        new PlanPoint(-textHeight, 0.0),
                        0.0,
                        ProfileTextAlignment.MiddleRight));
                }
                else
                {
                    labels.Add(new ProfileLabel(
                        ProfileElementKind.AxisYLabel,
                        FormatNumber(elevation),
                        new PlanPoint(-textHeight, y),
                        0.0,
                        ProfileTextAlignment.MiddleRight));
                }
            }

            // 5. Характерные точки: начало и конец трассы, края участков (разрывов), минимум и максимум.
            foreach (CharacteristicPoint point in SelectCharacteristicPoints(profile, textHeight * LabelSpacingFactor))
            {
                labels.Add(new ProfileLabel(
                    ProfileElementKind.DistanceLabel,
                    FormatNumber(point.Distance),
                    new PlanPoint(point.Distance, -gap),
                    Math.PI / 2.0,
                    ProfileTextAlignment.MiddleRight));

                if (double.IsNaN(point.Elevation))
                {
                    continue;
                }

                PlanPoint top = ToGraph(point.Distance, point.Elevation, datum, verticalScale);
                if (top.Y > 0.0)
                {
                    lines.Add(new ProfileLine(ProfileElementKind.Ordinate, new PlanPoint(point.Distance, 0.0), top));
                }

                labels.Add(new ProfileLabel(
                    ProfileElementKind.ElevationLabel,
                    FormatNumber(point.Elevation),
                    new PlanPoint(point.Distance, top.Y + gap),
                    Math.PI / 2.0,
                    ProfileTextAlignment.MiddleLeft));
            }

            return new ProfileLayout(profileLines, lines, labels, textHeight, datum, verticalScale);
        }

        /// <summary>Точка графика: X = пикет, Y = (Z − условный горизонт) × вертикальный масштаб.</summary>
        public static PlanPoint ToGraph(double distance, double elevation, double datum, double verticalScale)
        {
            return new PlanPoint(distance, (elevation - datum) * verticalScale);
        }

        /// <summary>Число в формате подписей графика (два знака после запятой, разделитель — точка).</summary>
        public static string FormatNumber(double value)
        {
            // Нормализация -0 в +0, чтобы не получить подпись «-0.00».
            double rounded = Math.Round(value, 2, MidpointRounding.AwayFromZero) + 0.0;
            return rounded.ToString(NumberFormat, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Округляет высоту текста вниз до «удобного» значения из ряда 1; 2; 2.5; 5 × 10^k.
        /// </summary>
        public static double NiceTextHeight(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0.0)
            {
                return 1.0;
            }

            double magnitude = Math.Pow(10.0, Math.Floor(Math.Log10(value)));
            double[] factors = { 5.0, 2.5, 2.0, 1.0 };
            foreach (double factor in factors)
            {
                if (factor * magnitude <= value * (1.0 + 1e-9))
                {
                    return factor * magnitude;
                }
            }

            return magnitude;
        }

        /// <summary>
        /// Шаг шкалы отметок на оси Y из ряда 1; 2; 5 × 10^k: не более <see cref="MaxAxisYIntervals"/> интервалов
        /// и не менее <see cref="LabelSpacingFactor"/> высот текста между соседними подписями.
        /// </summary>
        public static double AxisYStep(double elevationRange, double verticalScale, double textHeight)
        {
            if (!(elevationRange > 0.0))
            {
                return 1.0;
            }

            double minimum = Math.Max(elevationRange / MaxAxisYIntervals, textHeight * LabelSpacingFactor / verticalScale);
            double magnitude = Math.Pow(10.0, Math.Floor(Math.Log10(minimum)));
            double[] factors = { 1.0, 2.0, 5.0, 10.0 };
            foreach (double factor in factors)
            {
                if (factor * magnitude >= minimum * (1.0 - 1e-9))
                {
                    return factor * magnitude;
                }
            }

            return 10.0 * magnitude;
        }

        /// <summary>
        /// Отбирает характерные точки для ординат и подписей. Начало и конец трассы подписываются всегда,
        /// остальные точки (края участков профиля, минимум и максимум) — если они не ближе
        /// <paramref name="minSpacing"/> к уже отобранным, чтобы подписи не накладывались.
        /// </summary>
        private static List<CharacteristicPoint> SelectCharacteristicPoints(ProfileResult profile, double minSpacing)
        {
            var points = new List<CharacteristicPoint>();
            IReadOnlyList<ProfilePoint> first = profile.Segments[0];
            IReadOnlyList<ProfilePoint> last = profile.Segments[profile.Segments.Count - 1];

            // Начало и конец трассы (отметка известна, если трасса начинается/заканчивается на поверхности).
            AddPoint(points, 0.0, ElevationAt(profile, 0.0), 0.0, true);
            AddPoint(points, profile.TotalLength, ElevationAt(profile, profile.TotalLength), 0.0, true);

            // Первая и последняя точки профиля и края всех участков (границы разрывов поверхности).
            AddPoint(points, first[0].Distance, first[0].Elevation, minSpacing, false);
            AddPoint(points, last[last.Count - 1].Distance, last[last.Count - 1].Elevation, minSpacing, false);
            foreach (IReadOnlyList<ProfilePoint> segment in profile.Segments)
            {
                AddPoint(points, segment[0].Distance, segment[0].Elevation, minSpacing, false);
                AddPoint(points, segment[segment.Count - 1].Distance, segment[segment.Count - 1].Elevation, minSpacing, false);
            }

            // Переломные точки с экстремальными отметками.
            ProfilePoint minimum = first[0];
            ProfilePoint maximum = first[0];
            foreach (IReadOnlyList<ProfilePoint> segment in profile.Segments)
            {
                foreach (ProfilePoint point in segment)
                {
                    if (point.Elevation < minimum.Elevation)
                    {
                        minimum = point;
                    }

                    if (point.Elevation > maximum.Elevation)
                    {
                        maximum = point;
                    }
                }
            }

            AddPoint(points, minimum.Distance, minimum.Elevation, minSpacing, false);
            AddPoint(points, maximum.Distance, maximum.Elevation, minSpacing, false);

            points.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            return points;
        }

        private static void AddPoint(List<CharacteristicPoint> points, double distance, double elevation, double minSpacing, bool always)
        {
            for (int i = 0; i < points.Count; i++)
            {
                if (Math.Abs(points[i].Distance - distance) <= StationTolerance)
                {
                    // Та же точка: дополняем отметку, если она не была известна.
                    if (double.IsNaN(points[i].Elevation) && !double.IsNaN(elevation))
                    {
                        points[i] = new CharacteristicPoint(points[i].Distance, elevation);
                    }

                    return;
                }
            }

            if (!always)
            {
                foreach (CharacteristicPoint existing in points)
                {
                    if (Math.Abs(existing.Distance - distance) < minSpacing)
                    {
                        return;
                    }
                }
            }

            points.Add(new CharacteristicPoint(distance, elevation));
        }

        /// <summary>Отметка профиля точно в пикете <paramref name="distance"/> (NaN, если пикет вне поверхности).</summary>
        private static double ElevationAt(ProfileResult profile, double distance)
        {
            foreach (IReadOnlyList<ProfilePoint> segment in profile.Segments)
            {
                foreach (ProfilePoint point in segment)
                {
                    if (Math.Abs(point.Distance - distance) <= StationTolerance)
                    {
                        return point.Elevation;
                    }
                }
            }

            return double.NaN;
        }

        /// <summary>Характерная точка профиля для ординаты и подписей.</summary>
        private struct CharacteristicPoint
        {
            public CharacteristicPoint(double distance, double elevation)
            {
                Distance = distance;
                Elevation = elevation;
            }

            public double Distance { get; }

            public double Elevation { get; }
        }
    }
}
