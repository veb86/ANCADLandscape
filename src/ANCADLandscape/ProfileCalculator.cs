using System;
using System.Collections.Generic;
using ANCADLandscape.Core;

namespace ANCADLandscape
{
    /// <summary>
    /// Математический расчёт профиля высот поверхности по трассе.
    /// Эта часть класса не зависит от API AutoCAD: разбор граней в формате SubDMesh.FaceArray,
    /// аппроксимация дуг полилинии хордами, сбор характерных пикетов (вершины трассы и 2D-пересечения
    /// с рёбрами треугольников) и барицентрическая интерполяция отметок.
    /// Чтение SubDMesh и трассы из чертежа находится в файле ProfileCalculator.SubDMesh.cs.
    /// </summary>
    public static partial class ProfileCalculator
    {
        /// <summary>Количество знаков после запятой при округлении пикетов (1e-4).</summary>
        public const int StationDecimals = 4;

        /// <summary>Шаг аппроксимации дуговых сегментов полилинии хордами (в единицах чертежа).</summary>
        public const double ArcChordStep = 0.5;

        /// <summary>
        /// Максимальный центральный угол одной хорды дуги (5°) — чтобы и дуги малого радиуса,
        /// короче <see cref="ArcChordStep"/>, аппроксимировались несколькими хордами.
        /// </summary>
        public const double ArcChordMaxAngle = Math.PI / 36.0;

        /// <summary>
        /// Допуск в плане (в единицах чертежа): точка, лежащая не дальше этого расстояния от треугольника,
        /// считается принадлежащей ему. Покрывает погрешность округления пикетов до 1e-4.
        /// </summary>
        public const double PlanTolerance = 1e-3;

        /// <summary>Максимальное количество хорд при аппроксимации одной дуги (защита от вырожденных данных).</summary>
        private const int MaxArcChords = 100000;

        /// <summary>Относительный допуск вырожденности треугольника в плане (как в TinSurfaceBuilder).</summary>
        private const double DegeneracyTolerance = 1e-10;

        /// <summary>Совпадающие подряд вершины трассы (ближе этого расстояния) объединяются.</summary>
        private const double DuplicateVertexTolerance = 1e-9;

        /// <summary>
        /// Разбивает грани в формате SubDMesh.FaceArray ([n, i0, …, i(n-1), n, …]) на треугольники.
        /// Треугольные грани сохраняются как есть, многоугольники разбиваются «веером» от первой вершины.
        /// Грани с некорректными индексами или менее чем тремя вершинами пропускаются.
        /// </summary>
        /// <param name="faceArray">Массив граней SubDMesh.</param>
        /// <param name="vertexCount">Количество вершин сетки (для проверки индексов).</param>
        /// <returns>Плоский список троек индексов (i0, i1, i2, …).</returns>
        public static List<int> TriangulateFaceArray(IReadOnlyList<int> faceArray, int vertexCount)
        {
            if (faceArray == null)
            {
                throw new ArgumentNullException(nameof(faceArray));
            }

            var triangles = new List<int>();
            int position = 0;
            while (position < faceArray.Count)
            {
                int count = faceArray[position];
                position++;
                if (count <= 0 || position + count > faceArray.Count)
                {
                    // Повреждённый массив граней — дальнейший разбор невозможен.
                    break;
                }

                if (count >= 3 && AllIndicesValid(faceArray, position, count, vertexCount))
                {
                    int first = faceArray[position];
                    for (int k = 1; k + 1 < count; k++)
                    {
                        triangles.Add(first);
                        triangles.Add(faceArray[position + k]);
                        triangles.Add(faceArray[position + k + 1]);
                    }
                }

                position += count;
            }

            return triangles;
        }

        /// <summary>
        /// Аппроксимирует дуговой сегмент полилинии (Bulge ≠ 0) короткими хордами длиной не более
        /// <paramref name="chordStep"/> и с центральным углом не более <see cref="ArcChordMaxAngle"/>.
        /// </summary>
        /// <param name="start">Начальная вершина сегмента.</param>
        /// <param name="end">Конечная вершина сегмента.</param>
        /// <param name="bulge">Кривизна сегмента: tg(θ/4), положительная — дуга против часовой стрелки.</param>
        /// <param name="chordStep">Максимальная длина хорды.</param>
        /// <returns>Промежуточные точки дуги и конечная вершина (начальная вершина не включается).</returns>
        public static List<PlanPoint> ApproximateArc(PlanPoint start, PlanPoint end, double bulge, double chordStep)
        {
            if (double.IsNaN(chordStep) || chordStep <= 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(chordStep), "Шаг аппроксимации дуги должен быть положительным.");
            }

            var points = new List<PlanPoint>();
            double dx = end.X - start.X;
            double dy = end.Y - start.Y;
            double chord = Math.Sqrt(dx * dx + dy * dy);
            if (bulge == 0.0 || double.IsNaN(bulge) || double.IsInfinity(bulge) || chord <= DuplicateVertexTolerance)
            {
                points.Add(end);
                return points;
            }

            // Центральный угол дуги (со знаком) и радиус.
            double sweep = 4.0 * Math.Atan(bulge);
            double radius = chord / (2.0 * Math.Abs(Math.Sin(sweep / 2.0)));

            // Центр лежит на перпендикуляре к хорде, восстановленном из её середины.
            double offset = chord / 2.0 * (1.0 - bulge * bulge) / (2.0 * bulge);
            double centerX = (start.X + end.X) / 2.0 - dy / chord * offset;
            double centerY = (start.Y + end.Y) / 2.0 + dx / chord * offset;

            double arcLength = radius * Math.Abs(sweep);
            double byLength = Math.Ceiling(arcLength / chordStep);
            double byAngle = Math.Ceiling(Math.Abs(sweep) / ArcChordMaxAngle);
            int chords = (int)Math.Min(MaxArcChords, Math.Max(1.0, Math.Max(byLength, byAngle)));

            double startAngle = Math.Atan2(start.Y - centerY, start.X - centerX);
            for (int k = 1; k < chords; k++)
            {
                double angle = startAngle + sweep * k / chords;
                points.Add(new PlanPoint(centerX + radius * Math.Cos(angle), centerY + radius * Math.Sin(angle)));
            }

            // Конечная вершина добавляется точно, без накопленной погрешности.
            points.Add(end);
            return points;
        }

        /// <summary>
        /// Удаляет из трассы нечисловые вершины и вершины, совпадающие в плане с предыдущей.
        /// </summary>
        public static List<PlanPoint> CleanTrace(IEnumerable<PlanPoint> trace)
        {
            if (trace == null)
            {
                throw new ArgumentNullException(nameof(trace));
            }

            var result = new List<PlanPoint>();
            foreach (PlanPoint point in trace)
            {
                if (!IsFinite(point.X) || !IsFinite(point.Y))
                {
                    continue;
                }

                if (result.Count > 0)
                {
                    PlanPoint last = result[result.Count - 1];
                    double dx = point.X - last.X;
                    double dy = point.Y - last.Y;
                    if (dx * dx + dy * dy <= DuplicateVertexTolerance * DuplicateVertexTolerance)
                    {
                        continue;
                    }
                }

                result.Add(point);
            }

            return result;
        }

        /// <summary>Округление пикета до 1e-4 (с нормализацией -0 в +0).</summary>
        public static double RoundStation(double distance)
        {
            return Math.Round(distance, StationDecimals, MidpointRounding.AwayFromZero) + 0.0;
        }

        /// <summary>
        /// Точка трассы на заданном расстоянии от её начала (аналог Curve.GetPointAtDist для 2D-проекции трассы).
        /// </summary>
        /// <param name="trace">Вершины трассы в плане.</param>
        /// <param name="distance">Расстояние от начальной вершины по 2D-проекции.</param>
        public static PlanPoint GetPointAtDist(IReadOnlyList<PlanPoint> trace, double distance)
        {
            List<PlanPoint> path = CleanTrace(trace);
            if (path.Count == 0)
            {
                throw new ArgumentException("Трасса не содержит вершин.", nameof(trace));
            }

            double[] xs;
            double[] ys;
            double[] cumulative;
            BuildLocalPath(path, 0.0, 0.0, out xs, out ys, out cumulative);
            double x;
            double y;
            PointAtDistance(xs, ys, cumulative, distance, out x, out y);
            return new PlanPoint(x, y);
        }

        /// <summary>
        /// Рассчитывает профиль высот поверхности вдоль трассы.
        /// </summary>
        /// <param name="vertices">Вершины поверхности (X, Y, Z).</param>
        /// <param name="triangleIndices">Индексы треугольников — плоский список троек.</param>
        /// <param name="trace">Вершины трассы в плане (дуги уже аппроксимированы хордами).</param>
        /// <returns>Участки профиля, пикеты и статистика.</returns>
        /// <exception cref="ProfileBuildException">Трасса нулевой длины или не проходит по граням поверхности.</exception>
        public static ProfileResult Calculate(
            IReadOnlyList<SurveyPoint> vertices,
            IReadOnlyList<int> triangleIndices,
            IReadOnlyList<PlanPoint> trace)
        {
            if (vertices == null)
            {
                throw new ArgumentNullException(nameof(vertices));
            }

            if (triangleIndices == null)
            {
                throw new ArgumentNullException(nameof(triangleIndices));
            }

            if (trace == null)
            {
                throw new ArgumentNullException(nameof(trace));
            }

            // 1. Трасса: локальные координаты (начало — первая вершина трассы) повышают точность
            //    вычислений при больших геодезических координатах.
            List<PlanPoint> path = CleanTrace(trace);
            if (path.Count < 2)
            {
                throw new ProfileBuildException("Трасса имеет нулевую длину в плане (проекция на XY вырождается в точку).");
            }

            double originX = path[0].X;
            double originY = path[0].Y;
            double[] xs;
            double[] ys;
            double[] cumulative;
            BuildLocalPath(path, originX, originY, out xs, out ys, out cumulative);
            double totalLength = cumulative[cumulative.Length - 1];

            // 2. Треугольники поверхности: предварительный отсев по габариту трассы и вырожденности.
            double traceMinX = double.PositiveInfinity;
            double traceMinY = double.PositiveInfinity;
            double traceMaxX = double.NegativeInfinity;
            double traceMaxY = double.NegativeInfinity;
            for (int i = 0; i < xs.Length; i++)
            {
                traceMinX = Math.Min(traceMinX, xs[i]);
                traceMinY = Math.Min(traceMinY, ys[i]);
                traceMaxX = Math.Max(traceMaxX, xs[i]);
                traceMaxY = Math.Max(traceMaxY, ys[i]);
            }

            int degenerate;
            List<Triangle> triangles = CollectTriangles(
                vertices,
                triangleIndices,
                originX,
                originY,
                traceMinX - PlanTolerance,
                traceMinY - PlanTolerance,
                traceMaxX + PlanTolerance,
                traceMaxY + PlanTolerance,
                out degenerate);

            if (triangles.Count == 0)
            {
                throw new ProfileBuildException("Трасса не проходит по граням поверхности (в габарите трассы нет ни одного треугольника).");
            }

            var grid = new TriangleGrid(triangles);
            var candidates = new List<int>();

            // 3. Характерные пикеты: вершины трассы и пересечения сегментов трассы с рёбрами треугольников.
            var stations = new SortedSet<double>();
            for (int i = 0; i < cumulative.Length; i++)
            {
                stations.Add(RoundStation(cumulative[i]));
            }

            for (int i = 0; i + 1 < xs.Length; i++)
            {
                double segmentLength = cumulative[i + 1] - cumulative[i];
                grid.QuerySegment(xs[i], ys[i], xs[i + 1], ys[i + 1], candidates);
                foreach (int index in candidates)
                {
                    Triangle triangle = triangles[index];
                    AddEdgeIntersections(xs[i], ys[i], xs[i + 1], ys[i + 1], triangle.AX, triangle.AY, triangle.BX, triangle.BY, cumulative[i], segmentLength, totalLength, stations);
                    AddEdgeIntersections(xs[i], ys[i], xs[i + 1], ys[i + 1], triangle.BX, triangle.BY, triangle.CX, triangle.CY, cumulative[i], segmentLength, totalLength, stations);
                    AddEdgeIntersections(xs[i], ys[i], xs[i + 1], ys[i + 1], triangle.CX, triangle.CY, triangle.AX, triangle.AY, cumulative[i], segmentLength, totalLength, stations);
                }
            }

            // 4. Отметки в пикетах (барицентрическая интерполяция) и разбиение на участки по разрывам.
            var segments = new List<IReadOnlyList<ProfilePoint>>();
            List<ProfilePoint> current = null;
            int outside = 0;
            double previousStation = double.NaN;

            foreach (double station in stations)
            {
                double x;
                double y;
                PointAtDistance(xs, ys, cumulative, station, out x, out y);
                double z = SurfaceElevation(grid, triangles, x, y, candidates);

                if (double.IsNaN(z))
                {
                    outside++;
                    outside += CloseSegment(segments, ref current);
                }
                else
                {
                    // Между соседними пикетами трасса лежит в одном треугольнике либо целиком вне поверхности
                    // (все пересечения с рёбрами уже являются пикетами). Поэтому достаточно проверить середину
                    // интервала: если она вне граней (вырез, отброшенное длинное ребро), край обрыва
                    // не соединяется ложной прямой — начинается новый участок.
                    if (current != null)
                    {
                        double middle = (previousStation + station) / 2.0;
                        double mx;
                        double my;
                        PointAtDistance(xs, ys, cumulative, middle, out mx, out my);
                        if (double.IsNaN(SurfaceElevation(grid, triangles, mx, my, candidates)))
                        {
                            outside += CloseSegment(segments, ref current);
                        }
                    }

                    if (current == null)
                    {
                        current = new List<ProfilePoint>();
                    }

                    current.Add(new ProfilePoint(station, z));
                }

                previousStation = station;
            }

            outside += CloseSegment(segments, ref current);

            if (segments.Count == 0)
            {
                throw new ProfileBuildException("Трасса не проходит по граням поверхности: не найдено ни одного участка профиля.");
            }

            return new ProfileResult(totalLength, segments, stations.Count, outside, triangles.Count, degenerate);
        }

        /// <summary>
        /// Завершает текущий участок профиля. Участок из одной точки (касание поверхности в точке)
        /// не может быть изображён полилинией и отбрасывается.
        /// </summary>
        /// <returns>Количество отброшенных точек.</returns>
        private static int CloseSegment(List<IReadOnlyList<ProfilePoint>> segments, ref List<ProfilePoint> current)
        {
            int dropped = 0;
            if (current != null)
            {
                if (current.Count >= 2)
                {
                    segments.Add(current);
                }
                else
                {
                    dropped = current.Count;
                }
            }

            current = null;
            return dropped;
        }

        /// <summary>Вершины трассы в локальных координатах и накопленные расстояния до каждой вершины.</summary>
        private static void BuildLocalPath(
            List<PlanPoint> path,
            double originX,
            double originY,
            out double[] xs,
            out double[] ys,
            out double[] cumulative)
        {
            xs = new double[path.Count];
            ys = new double[path.Count];
            cumulative = new double[path.Count];
            for (int i = 0; i < path.Count; i++)
            {
                xs[i] = path[i].X - originX;
                ys[i] = path[i].Y - originY;
                if (i > 0)
                {
                    double dx = xs[i] - xs[i - 1];
                    double dy = ys[i] - ys[i - 1];
                    cumulative[i] = cumulative[i - 1] + Math.Sqrt(dx * dx + dy * dy);
                }
            }
        }

        /// <summary>Точка трассы на расстоянии <paramref name="distance"/> от начала (в локальных координатах).</summary>
        private static void PointAtDistance(double[] xs, double[] ys, double[] cumulative, double distance, out double x, out double y)
        {
            int last = cumulative.Length - 1;
            if (last == 0 || distance <= 0.0)
            {
                x = xs[0];
                y = ys[0];
                return;
            }

            if (distance >= cumulative[last])
            {
                x = xs[last];
                y = ys[last];
                return;
            }

            // Двоичный поиск сегмента, содержащего заданное расстояние.
            int index = Array.BinarySearch(cumulative, distance);
            if (index >= 0)
            {
                x = xs[index];
                y = ys[index];
                return;
            }

            int end = ~index;
            int start = end - 1;
            double length = cumulative[end] - cumulative[start];
            double t = length > 0.0 ? (distance - cumulative[start]) / length : 0.0;
            x = xs[start] + (xs[end] - xs[start]) * t;
            y = ys[start] + (ys[end] - ys[start]) * t;
        }

        /// <summary>
        /// Добавляет пикеты пересечения сегмента трассы (p0, p1) с ребром треугольника (a, b) в плане XY.
        /// </summary>
        private static void AddEdgeIntersections(
            double p0x,
            double p0y,
            double p1x,
            double p1y,
            double ax,
            double ay,
            double bx,
            double by,
            double startDistance,
            double segmentLength,
            double totalLength,
            SortedSet<double> stations)
        {
            double rx = p1x - p0x;
            double ry = p1y - p0y;
            double sx = bx - ax;
            double sy = by - ay;
            double edgeLength = Math.Sqrt(sx * sx + sy * sy);
            if (segmentLength <= 0.0 || edgeLength <= 0.0)
            {
                return;
            }

            double qx = ax - p0x;
            double qy = ay - p0y;
            double denominator = rx * sy - ry * sx;
            // Допуски параметров соответствуют допуску в плане PlanTolerance.
            double segmentTolerance = PlanTolerance / segmentLength;
            double edgeTolerance = PlanTolerance / edgeLength;

            if (Math.Abs(denominator) > 1e-12 * segmentLength * edgeLength)
            {
                double t = (qx * sy - qy * sx) / denominator;
                double u = (qx * ry - qy * rx) / denominator;
                if (t >= -segmentTolerance && t <= 1.0 + segmentTolerance && u >= -edgeTolerance && u <= 1.0 + edgeTolerance)
                {
                    AddStation(startDistance + Clamp01(t) * segmentLength, totalLength, stations);
                }

                return;
            }

            // Ребро параллельно сегменту: если они лежат на одной прямой, пикетами становятся
            // вершины ребра, попавшие на сегмент.
            double distanceToLine = Math.Abs(qx * ry - qy * rx) / segmentLength;
            if (distanceToLine > PlanTolerance)
            {
                return;
            }

            double ta = (qx * rx + qy * ry) / (segmentLength * segmentLength);
            double tb = ((bx - p0x) * rx + (by - p0y) * ry) / (segmentLength * segmentLength);
            if (ta >= -segmentTolerance && ta <= 1.0 + segmentTolerance)
            {
                AddStation(startDistance + Clamp01(ta) * segmentLength, totalLength, stations);
            }

            if (tb >= -segmentTolerance && tb <= 1.0 + segmentTolerance)
            {
                AddStation(startDistance + Clamp01(tb) * segmentLength, totalLength, stations);
            }
        }

        private static void AddStation(double distance, double totalLength, SortedSet<double> stations)
        {
            double clamped = Math.Max(0.0, Math.Min(totalLength, distance));
            stations.Add(RoundStation(clamped));
        }

        /// <summary>
        /// Отметка поверхности в точке (x, y) локальных координат: поиск треугольника, в 2D-проекцию которого
        /// попадает точка, и барицентрическая интерполяция Z по его вершинам.
        /// </summary>
        /// <returns>Отметка Z или NaN, если точка вне граней поверхности.</returns>
        private static double SurfaceElevation(TriangleGrid grid, List<Triangle> triangles, double x, double y, List<int> candidates)
        {
            grid.Query(x - PlanTolerance, y - PlanTolerance, x + PlanTolerance, y + PlanTolerance, candidates);

            int best = -1;
            double bestMargin = double.NegativeInfinity;
            foreach (int index in candidates)
            {
                Triangle triangle = triangles[index];
                if (x < triangle.MinX - PlanTolerance || x > triangle.MaxX + PlanTolerance ||
                    y < triangle.MinY - PlanTolerance || y > triangle.MaxY + PlanTolerance)
                {
                    continue;
                }

                double margin = triangle.InsideMargin(x, y);
                if (margin > bestMargin)
                {
                    bestMargin = margin;
                    best = index;
                }
            }

            if (best < 0 || bestMargin < -PlanTolerance)
            {
                return double.NaN;
            }

            return triangles[best].Interpolate(x, y);
        }

        /// <summary>
        /// Формирует список треугольников в локальных координатах, отбрасывая треугольники вне габарита трассы,
        /// с некорректными индексами или нечисловыми координатами и вырожденные в плане (вертикальные).
        /// </summary>
        private static List<Triangle> CollectTriangles(
            IReadOnlyList<SurveyPoint> vertices,
            IReadOnlyList<int> triangleIndices,
            double originX,
            double originY,
            double minX,
            double minY,
            double maxX,
            double maxY,
            out int degenerate)
        {
            var triangles = new List<Triangle>();
            degenerate = 0;
            for (int t = 0; t + 2 < triangleIndices.Count; t += 3)
            {
                int i0 = triangleIndices[t];
                int i1 = triangleIndices[t + 1];
                int i2 = triangleIndices[t + 2];
                if (!IsValidIndex(i0, vertices.Count) || !IsValidIndex(i1, vertices.Count) || !IsValidIndex(i2, vertices.Count))
                {
                    degenerate++;
                    continue;
                }

                SurveyPoint a = vertices[i0];
                SurveyPoint b = vertices[i1];
                SurveyPoint c = vertices[i2];
                if (!IsFinite(a) || !IsFinite(b) || !IsFinite(c))
                {
                    degenerate++;
                    continue;
                }

                var triangle = new Triangle(
                    a.X - originX, a.Y - originY, a.Z,
                    b.X - originX, b.Y - originY, b.Z,
                    c.X - originX, c.Y - originY, c.Z);

                // Отсев по габариту (BoundingBox): треугольник не может пересекать трассу.
                if (triangle.MaxX < minX || triangle.MinX > maxX || triangle.MaxY < minY || triangle.MinY > maxY)
                {
                    continue;
                }

                if (triangle.IsDegenerate)
                {
                    degenerate++;
                    continue;
                }

                triangles.Add(triangle);
            }

            return triangles;
        }

        private static bool AllIndicesValid(IReadOnlyList<int> faceArray, int start, int count, int vertexCount)
        {
            for (int k = 0; k < count; k++)
            {
                if (!IsValidIndex(faceArray[start + k], vertexCount))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsValidIndex(int index, int count)
        {
            return index >= 0 && index < count;
        }

        private static double Clamp01(double value)
        {
            return value < 0.0 ? 0.0 : (value > 1.0 ? 1.0 : value);
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static bool IsFinite(SurveyPoint point)
        {
            return IsFinite(point.X) && IsFinite(point.Y) && IsFinite(point.Z);
        }

        /// <summary>
        /// Треугольник поверхности в локальных координатах, ориентированный против часовой стрелки в плане,
        /// с габаритом и предвычисленными величинами для барицентрической интерполяции.
        /// </summary>
        private struct Triangle
        {
            public readonly double AX;
            public readonly double AY;
            public readonly double AZ;
            public readonly double BX;
            public readonly double BY;
            public readonly double BZ;
            public readonly double CX;
            public readonly double CY;
            public readonly double CZ;
            public readonly double MinX;
            public readonly double MinY;
            public readonly double MaxX;
            public readonly double MaxY;

            /// <summary>Удвоенная площадь треугольника в плане (положительная после ориентации).</summary>
            private readonly double _area2;
            private readonly double _lengthAB;
            private readonly double _lengthBC;
            private readonly double _lengthCA;

            public Triangle(double ax, double ay, double az, double bx, double by, double bz, double cx, double cy, double cz)
            {
                double cross = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
                if (cross < 0.0)
                {
                    // Ориентируем против часовой стрелки: меняем местами вершины B и C.
                    double tx = bx;
                    double ty = by;
                    double tz = bz;
                    bx = cx;
                    by = cy;
                    bz = cz;
                    cx = tx;
                    cy = ty;
                    cz = tz;
                    cross = -cross;
                }

                AX = ax;
                AY = ay;
                AZ = az;
                BX = bx;
                BY = by;
                BZ = bz;
                CX = cx;
                CY = cy;
                CZ = cz;
                MinX = Math.Min(ax, Math.Min(bx, cx));
                MinY = Math.Min(ay, Math.Min(by, cy));
                MaxX = Math.Max(ax, Math.Max(bx, cx));
                MaxY = Math.Max(ay, Math.Max(by, cy));
                _area2 = cross;
                _lengthAB = Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
                _lengthBC = Math.Sqrt((cx - bx) * (cx - bx) + (cy - by) * (cy - by));
                _lengthCA = Math.Sqrt((ax - cx) * (ax - cx) + (ay - cy) * (ay - cy));
            }

            /// <summary>Треугольник вырожден в плане (нулевая площадь проекции, например вертикальная грань).</summary>
            public bool IsDegenerate
            {
                get
                {
                    double longest = Math.Max(_lengthAB, Math.Max(_lengthBC, _lengthCA));
                    return longest <= 0.0 || _area2 <= DegeneracyTolerance * longest * longest;
                }
            }

            /// <summary>
            /// Наименьшее расстояние со знаком от точки до сторон треугольника:
            /// положительное — точка внутри, отрицательное — снаружи (на это расстояние от ближайшей стороны).
            /// </summary>
            public double InsideMargin(double x, double y)
            {
                double dAB = ((BX - AX) * (y - AY) - (BY - AY) * (x - AX)) / _lengthAB;
                double dBC = ((CX - BX) * (y - BY) - (CY - BY) * (x - BX)) / _lengthBC;
                double dCA = ((AX - CX) * (y - CY) - (AY - CY) * (x - CX)) / _lengthCA;
                return Math.Min(dAB, Math.Min(dBC, dCA));
            }

            /// <summary>Отметка Z в точке (x, y) на плоскости треугольника через барицентрические координаты.</summary>
            public double Interpolate(double x, double y)
            {
                double wA = ((BX - x) * (CY - y) - (BY - y) * (CX - x)) / _area2;
                double wB = ((CX - x) * (AY - y) - (CY - y) * (AX - x)) / _area2;
                double wC = 1.0 - wA - wB;
                return wA * AZ + wB * BZ + wC * CZ;
            }
        }

        /// <summary>
        /// Равномерная сетка-индекс треугольников по их габаритам (BoundingBox) для быстрого отсева
        /// при поиске пересечений с трассой и треугольника, содержащего точку.
        /// </summary>
        private sealed class TriangleGrid
        {
            private readonly double _minX;
            private readonly double _minY;
            private readonly double _maxX;
            private readonly double _maxY;
            private readonly double _cellSize;
            private readonly int _columns;
            private readonly int _rows;
            private readonly List<int>[] _cells;
            private readonly int[] _stamps;
            private int _stamp;

            public TriangleGrid(List<Triangle> triangles)
            {
                _minX = double.PositiveInfinity;
                _minY = double.PositiveInfinity;
                _maxX = double.NegativeInfinity;
                _maxY = double.NegativeInfinity;
                foreach (Triangle t in triangles)
                {
                    _minX = Math.Min(_minX, t.MinX);
                    _minY = Math.Min(_minY, t.MinY);
                    _maxX = Math.Max(_maxX, t.MaxX);
                    _maxY = Math.Max(_maxY, t.MaxY);
                }

                double width = Math.Max(_maxX - _minX, 1e-9);
                double height = Math.Max(_maxY - _minY, 1e-9);

                // Около одного треугольника на ячейку; общее число ячеек ограничено.
                double cellSize = Math.Sqrt(width * height / triangles.Count);
                cellSize = Math.Max(cellSize, Math.Max(width, height) / 4096.0);
                int maxCells = 4 * triangles.Count + 16;
                while (CellCount(width, cellSize) * CellCount(height, cellSize) > maxCells)
                {
                    cellSize *= 1.5;
                }

                _cellSize = cellSize;
                _columns = (int)CellCount(width, cellSize);
                _rows = (int)CellCount(height, cellSize);
                _cells = new List<int>[_columns * _rows];
                _stamps = new int[triangles.Count];

                for (int i = 0; i < triangles.Count; i++)
                {
                    Triangle t = triangles[i];
                    int c0 = Column(t.MinX - PlanTolerance);
                    int c1 = Column(t.MaxX + PlanTolerance);
                    int r0 = Row(t.MinY - PlanTolerance);
                    int r1 = Row(t.MaxY + PlanTolerance);
                    for (int r = r0; r <= r1; r++)
                    {
                        for (int c = c0; c <= c1; c++)
                        {
                            int cell = r * _columns + c;
                            if (_cells[cell] == null)
                            {
                                _cells[cell] = new List<int>();
                            }

                            _cells[cell].Add(i);
                        }
                    }
                }
            }

            /// <summary>Треугольники, габарит которых может пересекать заданный прямоугольник.</summary>
            public void Query(double minX, double minY, double maxX, double maxY, List<int> result)
            {
                result.Clear();
                NextStamp();
                Collect(minX, minY, maxX, maxY, result);
            }

            /// <summary>Треугольники, габарит которых может пересекать отрезок (p0, p1).</summary>
            public void QuerySegment(double x0, double y0, double x1, double y1, List<int> result)
            {
                result.Clear();
                NextStamp();

                // Длинный отрезок проверяется по частям длиной не более ячейки, чтобы не перебирать
                // все ячейки габарита диагонального отрезка.
                double length = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
                int pieces = (int)Math.Min(1000000.0, Math.Max(1.0, Math.Ceiling(length / _cellSize)));
                for (int k = 0; k < pieces; k++)
                {
                    double ta = (double)k / pieces;
                    double tb = (double)(k + 1) / pieces;
                    double ax = x0 + (x1 - x0) * ta;
                    double ay = y0 + (y1 - y0) * ta;
                    double bx = x0 + (x1 - x0) * tb;
                    double by = y0 + (y1 - y0) * tb;
                    Collect(
                        Math.Min(ax, bx) - PlanTolerance,
                        Math.Min(ay, by) - PlanTolerance,
                        Math.Max(ax, bx) + PlanTolerance,
                        Math.Max(ay, by) + PlanTolerance,
                        result);
                }
            }

            private void Collect(double minX, double minY, double maxX, double maxY, List<int> result)
            {
                if (maxX < _minX || minX > _maxX || maxY < _minY || minY > _maxY)
                {
                    return;
                }

                int c0 = Column(minX);
                int c1 = Column(maxX);
                int r0 = Row(minY);
                int r1 = Row(maxY);
                for (int r = r0; r <= r1; r++)
                {
                    for (int c = c0; c <= c1; c++)
                    {
                        List<int> cell = _cells[r * _columns + c];
                        if (cell == null)
                        {
                            continue;
                        }

                        foreach (int index in cell)
                        {
                            if (_stamps[index] != _stamp)
                            {
                                _stamps[index] = _stamp;
                                result.Add(index);
                            }
                        }
                    }
                }
            }

            private void NextStamp()
            {
                _stamp++;
                if (_stamp == int.MaxValue)
                {
                    Array.Clear(_stamps, 0, _stamps.Length);
                    _stamp = 1;
                }
            }

            private int Column(double x)
            {
                return ClampIndex(Math.Floor((x - _minX) / _cellSize), _columns);
            }

            private int Row(double y)
            {
                return ClampIndex(Math.Floor((y - _minY) / _cellSize), _rows);
            }

            /// <summary>Номер ячейки, ограниченный размерами сетки (ограничение до приведения к int исключает переполнение).</summary>
            private static int ClampIndex(double value, int count)
            {
                if (!(value > 0.0))
                {
                    return 0;
                }

                return value >= count ? count - 1 : (int)value;
            }

            private static double CellCount(double size, double cellSize)
            {
                return Math.Max(1.0, Math.Ceiling(size / cellSize));
            }
        }
    }
}
