using System;
using System.Collections.Generic;
using System.Linq;
using ANCADLandscape.Core;
using Xunit;

namespace ANCADLandscape.Tests
{
    public class ProfileCalculatorTests
    {
        private const double Tolerance = 1e-6;

        [Fact]
        public void TriangulateFaceArray_KeepsTrianglesSplitsPolygonsAndSkipsInvalidFaces()
        {
            int[] faceArray =
            {
                3, 0, 1, 2,      // треугольник
                4, 0, 1, 2, 3,   // четырёхугольник -> 2 треугольника веером
                3, 0, 1, 9,      // индекс вне диапазона — пропускается
                2, 0, 1,         // «грань» из двух вершин — пропускается
            };

            List<int> triangles = ProfileCalculator.TriangulateFaceArray(faceArray, 4);

            Assert.Equal(new[] { 0, 1, 2, 0, 1, 2, 0, 2, 3 }, triangles);
        }

        [Fact]
        public void ApproximateArc_SemicircleLiesOnCircleWithShortChords()
        {
            var start = new PlanPoint(0, 0);
            var end = new PlanPoint(10, 0);

            // Bulge = 1 — полуокружность против часовой стрелки: центр (5; 0), радиус 5, проходит через (5; -5).
            List<PlanPoint> arc = ProfileCalculator.ApproximateArc(start, end, 1.0, ProfileCalculator.ArcChordStep);

            Assert.Equal(end, arc[arc.Count - 1]);
            var all = new List<PlanPoint> { start };
            all.AddRange(arc);
            foreach (PlanPoint p in all)
            {
                Assert.Equal(5.0, Math.Sqrt((p.X - 5) * (p.X - 5) + p.Y * p.Y), 9);
                Assert.True(p.Y <= 1e-9, "Дуга с положительным bulge от (0;0) к (10;0) проходит ниже хорды.");
            }

            for (int i = 1; i < all.Count; i++)
            {
                Assert.True(Distance(all[i - 1], all[i]) <= ProfileCalculator.ArcChordStep + 1e-9);
            }

            Assert.Contains(all, p => Math.Abs(p.X - 5) < 1e-9 && Math.Abs(p.Y + 5) < 1e-9);
        }

        [Fact]
        public void ApproximateArc_SmallArcIsSplitByAngle()
        {
            // Четверть окружности радиуса 0.1 короче шага 0.5, но всё равно делится на хорды по 5°.
            List<PlanPoint> arc = ProfileCalculator.ApproximateArc(
                new PlanPoint(0.1, 0), new PlanPoint(0, 0.1), Math.Tan(Math.PI / 8), ProfileCalculator.ArcChordStep);

            Assert.Equal(18, arc.Count);
            Assert.All(arc, p => Assert.Equal(0.1, Math.Sqrt(p.X * p.X + p.Y * p.Y), 9));
        }

        [Fact]
        public void ApproximateArc_ZeroBulgeReturnsEndPoint()
        {
            List<PlanPoint> arc = ProfileCalculator.ApproximateArc(new PlanPoint(0, 0), new PlanPoint(3, 4), 0.0, 0.5);
            Assert.Equal(new[] { new PlanPoint(3, 4) }, arc);
        }

        [Fact]
        public void CleanTrace_RemovesDuplicateAndNonFiniteVertices()
        {
            // Вертикальный участок 3D-полилинии проецируется в точку и не должен давать сегмент нулевой длины.
            var trace = new[]
            {
                new PlanPoint(0, 0), new PlanPoint(0, 0), new PlanPoint(double.NaN, 1), new PlanPoint(1, 0), new PlanPoint(1, 0),
            };

            Assert.Equal(new[] { new PlanPoint(0, 0), new PlanPoint(1, 0) }, ProfileCalculator.CleanTrace(trace));
        }

        [Fact]
        public void GetPointAtDist_InterpolatesAlongTwoDimensionalTrace()
        {
            var trace = new[] { new PlanPoint(0, 0), new PlanPoint(3, 4), new PlanPoint(3, 10) };

            Assert.Equal(new PlanPoint(1.5, 2), ProfileCalculator.GetPointAtDist(trace, 2.5));
            Assert.Equal(new PlanPoint(3, 7), ProfileCalculator.GetPointAtDist(trace, 8));
            Assert.Equal(new PlanPoint(3, 10), ProfileCalculator.GetPointAtDist(trace, 100));
        }

        [Fact]
        public void Calculate_PlanarSurface_ReproducesPlaneAndAddsEdgeIntersections()
        {
            Func<double, double, double> plane = (x, y) => 100.0 + 0.3 * x + 0.2 * y;
            List<SurveyPoint> vertices;
            List<int> triangles;
            Grid(10, 10, 1.0, plane, out vertices, out triangles);
            var trace = new[] { new PlanPoint(0.5, 0.3), new PlanPoint(9.5, 7.6) };

            ProfileResult profile = ProfileCalculator.Calculate(vertices, triangles, trace);

            double length = Math.Sqrt(9 * 9 + 7.3 * 7.3);
            Assert.Equal(length, profile.TotalLength, 9);
            ProfilePoint[] points = Assert.Single(profile.Segments).ToArray();
            Assert.Equal(0.0, points[0].Distance);
            Assert.Equal(ProfileCalculator.RoundStation(length), points[points.Length - 1].Distance);

            // 2 вершины трассы + пересечения с вертикальными (x = 1..9), горизонтальными (y = 1..7)
            // и одним диагональным (y = x − 1) рёбрами сетки.
            Assert.Equal(2 + 9 + 7 + 1, points.Length);
            Assert.Equal(profile.StationCount, points.Length);
            Assert.Equal(0, profile.StationsOutsideSurface);

            foreach (ProfilePoint point in points)
            {
                PlanPoint p = ProfileCalculator.GetPointAtDist(trace, point.Distance);
                Assert.Equal(plane(p.X, p.Y), point.Elevation, 9);
                // Пикеты округлены до 1e-4.
                Assert.Equal(Math.Round(point.Distance, 4), point.Distance);
            }

            // Пересечения с линиями сетки x = 1..9 присутствуют среди пикетов.
            for (int k = 1; k <= 9; k++)
            {
                double station = ProfileCalculator.RoundStation((k - 0.5) / 9.0 * length);
                Assert.Contains(points, p => Math.Abs(p.Distance - station) <= 1e-4);
            }

            Assert.Equal(plane(0.5, 0.3), profile.MinElevation, 9);
            Assert.Equal(plane(9.5, 7.6), profile.MaxElevation, 9);
            Assert.Equal(Math.Floor(profile.MinElevation), profile.Datum);
            Assert.Equal(profile.MaxElevation - profile.MinElevation, profile.ElevationRange, 9);
        }

        [Fact]
        public void Calculate_CapturesValleyBreakBetweenTraceVertices()
        {
            // «Лоток»: отметка 10 по краям и 0 в тальвеге x = 5. Трасса задана только двумя вершинами,
            // поэтому излом в точке x = 5 может попасть в профиль только как пересечение с ребром.
            var vertices = new List<SurveyPoint>
            {
                new SurveyPoint(0, 0, 10), new SurveyPoint(5, 0, 0), new SurveyPoint(10, 0, 10),
                new SurveyPoint(0, 10, 10), new SurveyPoint(5, 10, 0), new SurveyPoint(10, 10, 10),
            };
            var triangles = new List<int> { 0, 1, 4, 0, 4, 3, 1, 2, 5, 1, 5, 4 };
            var trace = new[] { new PlanPoint(1, 3), new PlanPoint(9, 3) };

            ProfileResult profile = ProfileCalculator.Calculate(vertices, triangles, trace);

            ProfilePoint[] points = Assert.Single(profile.Segments).ToArray();
            ProfilePoint valley = Assert.Single(points, p => Math.Abs(p.Distance - 4.0) < 1e-9);
            Assert.Equal(0.0, valley.Elevation, 9);
            Assert.Equal(0.0, profile.MinElevation, 9);
            Assert.Equal(8.0, points[0].Elevation, 9);
            Assert.Equal(8.0, points[points.Length - 1].Elevation, 9);
            Assert.Equal(0.0, profile.Datum);
        }

        [Fact]
        public void Calculate_SplitsProfileAtGapInsteadOfBridgingIt()
        {
            // Две площадки x ∈ [0; 4] и x ∈ [6; 10] с разрывом между ними; трасса начинается и заканчивается вне поверхности.
            List<SurveyPoint> left;
            List<int> leftTriangles;
            Grid(4, 2, 1.0, (x, y) => 50.0 + x, out left, out leftTriangles);
            List<SurveyPoint> right;
            List<int> rightTriangles;
            Grid(4, 2, 1.0, (x, y) => 70.0 + x, out right, out rightTriangles, 6.0);

            var vertices = left.Concat(right).ToList();
            var triangles = leftTriangles.Concat(rightTriangles.Select(i => i + left.Count)).ToList();
            var trace = new[] { new PlanPoint(-1, 1), new PlanPoint(11, 1) };

            ProfileResult profile = ProfileCalculator.Calculate(vertices, triangles, trace);

            Assert.Equal(2, profile.Segments.Count);
            IReadOnlyList<ProfilePoint> first = profile.Segments[0];
            IReadOnlyList<ProfilePoint> second = profile.Segments[1];
            Assert.Equal(1.0, first[0].Distance, 9);
            Assert.Equal(50.0, first[0].Elevation, 9);
            Assert.Equal(5.0, first[first.Count - 1].Distance, 9);
            Assert.Equal(54.0, first[first.Count - 1].Elevation, 9);
            Assert.Equal(7.0, second[0].Distance, 9);
            Assert.Equal(76.0, second[0].Elevation, 9);
            Assert.Equal(11.0, second[second.Count - 1].Distance, 9);
            Assert.Equal(80.0, second[second.Count - 1].Elevation, 9);

            // Пикеты трассы вне поверхности (начало и конец трассы) не попадают в профиль.
            Assert.Equal(2, profile.StationsOutsideSurface);
            Assert.Equal(12.0, profile.TotalLength, 9);
            Assert.Equal(8.0, profile.CoveredLength, 9);
            Assert.Equal(50.0, profile.Datum);
        }

        [Fact]
        public void Calculate_SplitsProfileAtConcaveNotchWhoseEdgesAreAdjacentStations()
        {
            // Поверхность в форме «П»: вырез x ∈ [1; 2], y ∈ [0; 2] (например, отброшенные длинные рёбра).
            // Края выреза — соседние пикеты, оба на поверхности, но соединять их прямой нельзя.
            List<SurveyPoint> vertices;
            List<int> triangles;
            Grid(3, 3, 1.0, (x, y) => 10.0 + y, out vertices, out triangles);
            var kept = new List<int>();
            for (int t = 0; t < triangles.Count; t += 3)
            {
                double cx = (vertices[triangles[t]].X + vertices[triangles[t + 1]].X + vertices[triangles[t + 2]].X) / 3.0;
                double cy = (vertices[triangles[t]].Y + vertices[triangles[t + 1]].Y + vertices[triangles[t + 2]].Y) / 3.0;
                if (cx > 1 && cx < 2 && cy < 2)
                {
                    continue;
                }

                kept.AddRange(triangles.Skip(t).Take(3));
            }

            var trace = new[] { new PlanPoint(0, 0.5), new PlanPoint(3, 0.5) };

            ProfileResult profile = ProfileCalculator.Calculate(vertices, kept, trace);

            Assert.Equal(2, profile.Segments.Count);
            Assert.Equal(1.0, profile.Segments[0].Last().Distance, 9);
            Assert.Equal(2.0, profile.Segments[1].First().Distance, 9);
            Assert.Equal(0, profile.StationsOutsideSurface);
        }

        [Fact]
        public void Calculate_ThrowsWhenTraceMissesSurface()
        {
            List<SurveyPoint> vertices;
            List<int> triangles;
            Grid(2, 2, 1.0, (x, y) => 1.0, out vertices, out triangles);

            Assert.Throws<ProfileBuildException>(() =>
                ProfileCalculator.Calculate(vertices, triangles, new[] { new PlanPoint(10, 10), new PlanPoint(20, 10) }));
            // Габарит трассы пересекает поверхность, но сама трасса проходит мимо граней.
            Assert.Throws<ProfileBuildException>(() =>
                ProfileCalculator.Calculate(vertices, triangles, new[] { new PlanPoint(-1, 3), new PlanPoint(3, 5) }));
        }

        [Fact]
        public void Calculate_ThrowsForZeroLengthTrace()
        {
            List<SurveyPoint> vertices;
            List<int> triangles;
            Grid(2, 2, 1.0, (x, y) => 1.0, out vertices, out triangles);

            Assert.Throws<ProfileBuildException>(() =>
                ProfileCalculator.Calculate(vertices, triangles, new[] { new PlanPoint(1, 1), new PlanPoint(1, 1) }));
        }

        [Fact]
        public void Calculate_SkipsVerticalFacesAndUsesLargeCoordinatesAccurately()
        {
            const double baseX = 452000.0;
            const double baseY = 7301000.0;
            Func<double, double, double> plane = (x, y) => 150.0 + 0.01 * (x - baseX) - 0.02 * (y - baseY);
            List<SurveyPoint> vertices;
            List<int> triangles;
            Grid(20, 20, 5.0, plane, out vertices, out triangles, baseX, baseY);

            // Вертикальная грань (нулевая площадь в плане) не участвует в расчёте.
            vertices.Add(new SurveyPoint(baseX + 50, baseY + 50, 0));
            vertices.Add(new SurveyPoint(baseX + 50, baseY + 50, 500));
            vertices.Add(new SurveyPoint(baseX + 60, baseY + 60, 0));
            triangles.AddRange(new[] { vertices.Count - 3, vertices.Count - 2, vertices.Count - 1 });

            var trace = new[] { new PlanPoint(baseX + 1.2345, baseY + 3.3), new PlanPoint(baseX + 97.1, baseY + 88.8) };

            ProfileResult profile = ProfileCalculator.Calculate(vertices, triangles, trace);

            Assert.Equal(1, profile.DegenerateTriangleCount);
            foreach (ProfilePoint point in Assert.Single(profile.Segments))
            {
                PlanPoint p = ProfileCalculator.GetPointAtDist(trace, point.Distance);
                Assert.Equal(plane(p.X, p.Y), point.Elevation, 6);
            }
        }

        [Fact]
        public void Calculate_ClosedPolygonTraceAlongArcsMatchesSurfaceEverywhere()
        {
            Func<double, double, double> surface = (x, y) => 20.0 + Math.Sin(x / 3.0) + 0.1 * y;
            var points = new List<SurveyPoint>();
            var random = new Random(7);
            for (int i = 0; i < 400; i++)
            {
                double x = random.NextDouble() * 30;
                double y = random.NextDouble() * 30;
                points.Add(new SurveyPoint(x, y, surface(x, y)));
            }

            TinMeshData mesh = TinSurfaceBuilder.Triangulate(points, 0.0);

            // Окружность радиуса 10, заданная двумя дугами с bulge = 1 (как замкнутая полилиния).
            var trace = new List<PlanPoint> { new PlanPoint(5, 15) };
            trace.AddRange(ProfileCalculator.ApproximateArc(new PlanPoint(5, 15), new PlanPoint(25, 15), 1.0, ProfileCalculator.ArcChordStep));
            trace.AddRange(ProfileCalculator.ApproximateArc(new PlanPoint(25, 15), new PlanPoint(5, 15), 1.0, ProfileCalculator.ArcChordStep));

            ProfileResult profile = ProfileCalculator.Calculate(mesh.Vertices, mesh.TriangleIndices, trace);

            Assert.Equal(2 * Math.PI * 10, profile.TotalLength, 1);
            AssertProfileMatchesSurface(mesh, trace, profile);
        }

        [Fact]
        public void Calculate_SampleSurvey_ProfileIsExactBetweenStationsAndBreaksAtFilteredBridges()
        {
            TinMeshData mesh = TinSurfaceBuilder.Triangulate(
                TinSurfaceBuilder.Deduplicate(SampleSurveyTests.LoadSample(), out _),
                15.0);

            // Коридор съёмки шириной 20 м изогнут: хорда от его начала к концу выходит за пределы
            // поверхности в средней части. Затем трасса возвращается к оси коридора.
            const double baseX = 452000.0;
            const double baseY = 7301000.0;
            var trace = new List<PlanPoint>
            {
                new PlanPoint(baseX + 5, baseY),
                new PlanPoint(baseX + 338, baseY + 183),
                new PlanPoint(baseX + 234, baseY + 75.6),
            };

            ProfileResult profile = ProfileCalculator.Calculate(mesh.Vertices, mesh.TriangleIndices, trace);

            Assert.True(profile.Segments.Count >= 2, "Хорда коридора выходит за пределы поверхности — профиль разбит на участки.");
            Assert.True(profile.CoveredLength < profile.TotalLength - 100.0);
            Assert.True(profile.StationsOutsideSurface > 0, "Часть пикетов хорды лежит вне поверхности.");
            AssertProfileMatchesSurface(mesh, trace, profile);
        }

        /// <summary>
        /// Трассы со слоя «ТРАССЫ» чертежа examples/sample-survey-points.dxf (см. add_profile_traces в
        /// examples/generate_sample_dxf.py) на поверхности, построенной по этим отметкам с лимитом ребра 15 м.
        /// </summary>
        [Fact]
        public void Calculate_SampleDrawingTraces_MatchExpectedProfiles()
        {
            TinMeshData mesh = TinSurfaceBuilder.Triangulate(
                TinSurfaceBuilder.Deduplicate(SampleSurveyTests.LoadSample(), out _),
                15.0);

            // 1. Полилиния по оси коридора — одна дуга радиусом 400 м от пикета 0 до пикета 400.
            PlanPoint start = SampleAxisPoint(0.0, 0.0);
            var axis = new List<PlanPoint> { start };
            axis.AddRange(ProfileCalculator.ApproximateArc(start, SampleAxisPoint(400.0, 0.0), Math.Tan(1.0 / 4.0), ProfileCalculator.ArcChordStep));

            ProfileResult axisProfile = ProfileCalculator.Calculate(mesh.Vertices, mesh.TriangleIndices, axis);

            Assert.Equal(400.0, axisProfile.TotalLength, 2);
            Assert.Single(axisProfile.Segments);
            foreach (ProfilePoint point in axisProfile.Segments[0])
            {
                // Отметки съёмки округлены до 0.01, между поперечниками — линейная интерполяция TIN.
                Assert.True(
                    Math.Abs(SampleElevation(point.Distance, 0.0) - point.Elevation) <= 0.02,
                    "Пикет " + point.Distance + ": " + point.Elevation);
            }

            Assert.Equal(150.0, axisProfile.Datum);
            AssertProfileMatchesSurface(mesh, axis, axisProfile);

            // 2. Отрезок — хорда коридора: в средней части проходит вне поверхности.
            var chord = new List<PlanPoint> { SampleAxisPoint(5.0, 0.0), SampleAxisPoint(390.0, 0.0) };
            ProfileResult chordProfile = ProfileCalculator.Calculate(mesh.Vertices, mesh.TriangleIndices, chord);

            Assert.Equal(2, chordProfile.Segments.Count);
            Assert.InRange(chordProfile.CoveredLength, 1.0, chordProfile.TotalLength / 2.0);
            AssertProfileMatchesSurface(mesh, chord, chordProfile);

            // 3. Поперечник шириной 30 м на пикете 200: поверхность — только в средних 20 м.
            var cross = new List<PlanPoint> { SampleAxisPoint(200.0, -15.0), SampleAxisPoint(200.0, 0.0), SampleAxisPoint(200.0, 15.0) };
            ProfileResult crossProfile = ProfileCalculator.Calculate(mesh.Vertices, mesh.TriangleIndices, cross);

            IReadOnlyList<ProfilePoint> covered = Assert.Single(crossProfile.Segments);
            Assert.Equal(30.0, crossProfile.TotalLength, 6);
            Assert.Equal(5.0, covered.First().Distance, 3);
            Assert.Equal(25.0, covered.Last().Distance, 3);
            Assert.Equal(2, crossProfile.StationsOutsideSurface);
            ProfilePoint middle = Assert.Single(covered, p => Math.Abs(p.Distance - 15.0) < 1e-3);
            Assert.Equal(Math.Round(SampleElevation(200.0, 0.0), 2), middle.Elevation, 6);
            AssertProfileMatchesSurface(mesh, cross, crossProfile);
        }

        /// <summary>Точка коридора съёмки (как axis_point в examples/generate_sample_dxf.py).</summary>
        private static PlanPoint SampleAxisPoint(double station, double offset)
        {
            const double radius = 400.0;
            double angle = station / radius;
            return new PlanPoint(
                452000.0 + radius * Math.Sin(angle) - Math.Sin(angle) * offset,
                7301000.0 + radius * (1.0 - Math.Cos(angle)) + Math.Cos(angle) * offset);
        }

        /// <summary>Рельеф тестовой съёмки (как elevation в examples/generate_sample_dxf.py).</summary>
        private static double SampleElevation(double station, double offset)
        {
            return 150.0 + 0.02 * station + 0.5 * Math.Sin(station / 40.0) + 0.002 * offset * offset / 10.0;
        }

        /// <summary>
        /// Независимая проверка перебором всех треугольников: внутри каждого участка профиль совпадает с
        /// поверхностью и в пикетах, и между ними (значит, учтены все изломы), а участки трассы между
        /// участками профиля действительно проходят вне граней.
        /// </summary>
        private static void AssertProfileMatchesSurface(TinMeshData mesh, IReadOnlyList<PlanPoint> trace, ProfileResult profile)
        {
            foreach (IReadOnlyList<ProfilePoint> segment in profile.Segments)
            {
                for (int i = 0; i < segment.Count; i++)
                {
                    PlanPoint p = ProfileCalculator.GetPointAtDist(trace, segment[i].Distance);
                    Assert.Equal(BruteForceElevation(mesh, p, 1e-3), segment[i].Elevation, 5);
                    if (i == 0)
                    {
                        continue;
                    }

                    for (int k = 1; k < 4; k++)
                    {
                        double t = k / 4.0;
                        double distance = segment[i - 1].Distance + (segment[i].Distance - segment[i - 1].Distance) * t;
                        double linear = segment[i - 1].Elevation + (segment[i].Elevation - segment[i - 1].Elevation) * t;
                        double actual = BruteForceElevation(mesh, ProfileCalculator.GetPointAtDist(trace, distance), 1e-3);
                        Assert.False(double.IsNaN(actual), "Участок профиля не должен проходить вне поверхности.");
                        // Пикеты округлены до 1e-4, поэтому излом может сместиться не более чем на 5e-5 —
                        // отклонение порядка 1e-5; пропущенный излом дал бы отклонение на порядки больше.
                        Assert.True(
                            Math.Abs(actual - linear) <= 1e-3,
                            "Между соседними пикетами профиль должен совпадать с поверхностью (пикет " + distance + ").");
                    }
                }
            }

            for (int s = 1; s < profile.Segments.Count; s++)
            {
                double from = profile.Segments[s - 1].Last().Distance;
                double to = profile.Segments[s].First().Distance;
                double middle = ProfileCalculator.GetPointAtDist(trace, (from + to) / 2.0).X;
                Assert.True(
                    double.IsNaN(BruteForceElevation(mesh, ProfileCalculator.GetPointAtDist(trace, (from + to) / 2.0), -1e-6)),
                    "Между участками профиля трасса должна проходить вне граней поверхности (x = " + middle + ").");
            }
        }

        /// <summary>
        /// Отметка поверхности перебором всех треугольников (NaN — точка вне граней). Сначала ищется
        /// треугольник, строго содержащий точку, и лишь затем — ближайший в пределах допуска, чтобы точка
        /// на общем ребре не «экстраполировалась» по соседнему треугольнику.
        /// </summary>
        private static double BruteForceElevation(TinMeshData mesh, PlanPoint p, double tolerance)
        {
            if (tolerance > 1e-9)
            {
                double strict = BruteForceElevation(mesh, p, 1e-9);
                if (!double.IsNaN(strict))
                {
                    return strict;
                }
            }


            for (int t = 0; t < mesh.TriangleIndices.Count; t += 3)
            {
                SurveyPoint a = mesh.Vertices[mesh.TriangleIndices[t]];
                SurveyPoint b = mesh.Vertices[mesh.TriangleIndices[t + 1]];
                SurveyPoint c = mesh.Vertices[mesh.TriangleIndices[t + 2]];
                double area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
                double wa = ((b.X - p.X) * (c.Y - p.Y) - (b.Y - p.Y) * (c.X - p.X)) / area;
                double wb = ((c.X - p.X) * (a.Y - p.Y) - (c.Y - p.Y) * (a.X - p.X)) / area;
                double wc = 1.0 - wa - wb;
                double scale = Math.Sqrt(Math.Abs(area));
                double eps = tolerance / scale;
                if (wa >= -eps && wb >= -eps && wc >= -eps)
                {
                    return wa * a.Z + wb * b.Z + wc * c.Z;
                }
            }

            return double.NaN;
        }

        /// <summary>Регулярная сетка nx × ny ячеек, каждая разбита на 2 треугольника.</summary>
        private static void Grid(
            int nx,
            int ny,
            double cell,
            Func<double, double, double> z,
            out List<SurveyPoint> vertices,
            out List<int> triangles,
            double offsetX = 0.0,
            double offsetY = 0.0)
        {
            vertices = new List<SurveyPoint>();
            triangles = new List<int>();
            for (int j = 0; j <= ny; j++)
            {
                for (int i = 0; i <= nx; i++)
                {
                    double x = offsetX + i * cell;
                    double y = offsetY + j * cell;
                    vertices.Add(new SurveyPoint(x, y, z(x, y)));
                }
            }

            for (int j = 0; j < ny; j++)
            {
                for (int i = 0; i < nx; i++)
                {
                    int v00 = j * (nx + 1) + i;
                    int v10 = v00 + 1;
                    int v01 = v00 + nx + 1;
                    int v11 = v01 + 1;
                    triangles.AddRange(new[] { v00, v10, v11, v00, v11, v01 });
                }
            }
        }

        private static double Distance(PlanPoint a, PlanPoint b)
        {
            return Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        }
    }
}
