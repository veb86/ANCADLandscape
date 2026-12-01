using System;
using System.Collections.Generic;
using System.Linq;
using ANCADLandscape.Core;
using Xunit;

namespace ANCADLandscape.Tests
{
    public class ProfileDrawerLayoutTests
    {
        [Fact]
        public void ProfileResult_DatumIsFloorOfMinimumElevation()
        {
            ProfileResult profile = Profile(100.0, Segment(0, 152.37, 40, 155.9, 100, 153.1));

            Assert.Equal(152.37, profile.MinElevation, 9);
            Assert.Equal(155.9, profile.MaxElevation, 9);
            Assert.Equal(152.0, profile.Datum);
            Assert.Equal(155.9 - 152.37, profile.ElevationRange, 9);

            Assert.Equal(-3.0, Profile(10.0, Segment(0, -2.5, 10, -1.0)).Datum);
        }

        [Fact]
        public void CreateLayout_ProfileLineUsesDatumAndVerticalScale()
        {
            ProfileResult profile = Profile(100.0, Segment(0, 152.37, 40, 155.9, 100, 153.1));

            ProfileLayout layout = ProfileDrawer.CreateLayout(profile, 10.0);

            IReadOnlyList<PlanPoint> line = Assert.Single(layout.ProfileLines);
            Assert.Equal(3, line.Count);
            AssertPoint(0.0, 3.7, line[0]);
            AssertPoint(40.0, 39.0, line[1]);
            AssertPoint(100.0, 11.0, line[2]);
            Assert.Equal(152.0, layout.Datum);
            Assert.Equal(10.0, layout.VerticalScale);
        }

        [Fact]
        public void CreateLayout_DrawsAxesAndDatumLabel()
        {
            ProfileResult profile = Profile(100.0, Segment(0, 152.37, 40, 155.9, 100, 153.1));

            ProfileLayout layout = ProfileDrawer.CreateLayout(profile, 2.0);

            ProfileLine axisX = Assert.Single(layout.Lines, l => l.Kind == ProfileElementKind.AxisX);
            AssertPoint(0.0, 0.0, axisX.Start);
            AssertPoint(100.0, 0.0, axisX.End);

            // Ось Y — в начале графика, до ближайшей целой отметки над максимумом (156): (156 − 152) × 2.
            ProfileLine axisY = Assert.Single(layout.Lines, l => l.Kind == ProfileElementKind.AxisY);
            AssertPoint(0.0, 0.0, axisY.Start);
            AssertPoint(0.0, 8.0, axisY.End);

            ProfileLabel datum = Assert.Single(layout.Labels, l => l.Kind == ProfileElementKind.DatumLabel);
            Assert.Equal("УГ 152.00", datum.Text);
            Assert.Equal(0.0, datum.Position.Y);
            Assert.True(datum.Position.X < 0.0, "Подпись условного горизонта — слева от оси Y.");
            Assert.Equal(ProfileTextAlignment.MiddleRight, datum.Alignment);

            // Шкала отметок: засечки и подписи кратны шагу и не выходят за ось Y.
            List<ProfileLabel> scale = layout.Labels.Where(l => l.Kind == ProfileElementKind.AxisYLabel).ToList();
            Assert.NotEmpty(scale);
            Assert.All(scale, l => Assert.InRange(l.Position.Y, 0.0 + 1e-9, 8.0 + 1e-9));
            Assert.Equal(scale.Count + 1, layout.Lines.Count(l => l.Kind == ProfileElementKind.AxisYTick));
        }

        [Fact]
        public void CreateLayout_LabelsStartAndEndOfTraceAndExtremes()
        {
            ProfileResult profile = Profile(
                100.00004,
                Segment(0, 152.37, 25, 151.2, 40, 155.9, 70, 154.0, 100.0, 153.1));

            ProfileLayout layout = ProfileDrawer.CreateLayout(profile, 1.0);

            string[] distances = Texts(layout, ProfileElementKind.DistanceLabel);
            string[] elevations = Texts(layout, ProfileElementKind.ElevationLabel);

            // Начало и конец трассы: X и Z (конец трассы совпадает с пикетом в пределах округления 1e-4).
            Assert.Contains("0.00", distances);
            Assert.Contains("100.00", distances);
            Assert.Contains("152.37", elevations);
            Assert.Contains("153.10", elevations);

            // Характерные точки: минимум и максимум.
            Assert.Contains("25.00", distances);
            Assert.Contains("151.20", elevations);
            Assert.Contains("40.00", distances);
            Assert.Contains("155.90", elevations);

            // Ордината проводится от оси X до точки профиля.
            ProfileLine ordinate = Assert.Single(layout.Lines, l => l.Kind == ProfileElementKind.Ordinate && l.Start.X == 40.0);
            AssertPoint(40.0, 0.0, ordinate.Start);
            AssertPoint(40.0, 155.9 - 151.0, ordinate.End);

            // Подписи вдоль ординат повёрнуты на 90°.
            Assert.All(
                layout.Labels.Where(l => l.Kind == ProfileElementKind.DistanceLabel || l.Kind == ProfileElementKind.ElevationLabel),
                l => Assert.Equal(Math.PI / 2.0, l.Rotation, 12));
        }

        [Fact]
        public void CreateLayout_DrawsSeparateLinesAndLabelsGapEdges()
        {
            // Трасса начинается вне поверхности: в начале подписывается только расстояние.
            ProfileResult profile = Profile(
                1000.0,
                Segment(100, 10.5, 400, 12),
                Segment(600, 15, 1000, 11));

            ProfileLayout layout = ProfileDrawer.CreateLayout(profile, 1.0);

            Assert.Equal(2, layout.ProfileLines.Count);
            string[] distances = Texts(layout, ProfileElementKind.DistanceLabel);
            Assert.Equal(new[] { "0.00", "100.00", "400.00", "600.00", "1000.00" }, distances);
            Assert.Equal(new[] { "10.50", "12.00", "15.00", "11.00" }, Texts(layout, ProfileElementKind.ElevationLabel));
            Assert.Equal(4, layout.Lines.Count(l => l.Kind == ProfileElementKind.Ordinate));
        }

        [Fact]
        public void CreateLayout_SkipsCrowdedCharacteristicPoints()
        {
            // Высота текста — 1000 / 80 = 12.5 → 10; минимум в 1 м от начала не подписывается.
            ProfileResult profile = Profile(1000.0, Segment(0, 20, 1, 5, 1000, 30));

            ProfileLayout layout = ProfileDrawer.CreateLayout(profile, 1.0);

            Assert.Equal(10.0, layout.TextHeight);
            Assert.Equal(new[] { "0.00", "1000.00" }, Texts(layout, ProfileElementKind.DistanceLabel));
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(-1.0)]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        public void CreateLayout_RejectsInvalidVerticalScale(double scale)
        {
            ProfileResult profile = Profile(10.0, Segment(0, 1, 10, 2));
            Assert.Throws<ArgumentOutOfRangeException>(() => ProfileDrawer.CreateLayout(profile, scale));
        }

        [Theory]
        [InlineData(12.5, 10.0)]
        [InlineData(1.25, 1.0)]
        [InlineData(0.3, 0.25)]
        [InlineData(0.06, 0.05)]
        [InlineData(2.0, 2.0)]
        [InlineData(4.9, 2.5)]
        [InlineData(0.0, 1.0)]
        public void NiceTextHeight_RoundsDownToPreferredValues(double value, double expected)
        {
            Assert.Equal(expected, ProfileDrawer.NiceTextHeight(value), 12);
        }

        [Theory]
        [InlineData(4.0, 1.0, 0.1, 0.5)]
        [InlineData(4.0, 10.0, 0.1, 0.5)]
        [InlineData(4.0, 1.0, 1.0, 2.0)]
        [InlineData(37.0, 1.0, 0.1, 5.0)]
        [InlineData(1.0, 1.0, 0.01, 0.1)]
        public void AxisYStep_LimitsIntervalCountAndLabelOverlap(double range, double scale, double textHeight, double expected)
        {
            double step = ProfileDrawer.AxisYStep(range, scale, textHeight);

            Assert.Equal(expected, step, 12);
            Assert.True(range / step <= ProfileDrawer.MaxAxisYIntervals + 1e-9);
            Assert.True(step * scale >= textHeight * ProfileDrawer.LabelSpacingFactor - 1e-9);
        }

        [Theory]
        [InlineData(152.0, "152.00")]
        [InlineData(1.125, "1.13")]
        [InlineData(-0.001, "0.00")]
        [InlineData(1234.5678, "1234.57")]
        public void FormatNumber_UsesTwoDecimalsAndInvariantCulture(double value, string expected)
        {
            Assert.Equal(expected, ProfileDrawer.FormatNumber(value));
        }

        [Fact]
        public void CreateLayout_FromCalculatedProfile_EndLabelsMatchTrace()
        {
            var vertices = new List<SurveyPoint>
            {
                new SurveyPoint(0, 0, 100), new SurveyPoint(10, 0, 110), new SurveyPoint(10, 10, 120), new SurveyPoint(0, 10, 110),
            };
            var triangles = new List<int> { 0, 1, 2, 0, 2, 3 };
            var trace = new[] { new PlanPoint(0.123456, 1), new PlanPoint(9.87654, 3.3333) };

            ProfileResult profile = ProfileCalculator.Calculate(vertices, triangles, trace);
            ProfileLayout layout = ProfileDrawer.CreateLayout(profile, 1.0);

            string[] elevations = Texts(layout, ProfileElementKind.ElevationLabel);
            Assert.Equal(ProfileDrawer.FormatNumber(100 + 0.123456 + 1), elevations.First());
            Assert.Equal(ProfileDrawer.FormatNumber(100 + 9.87654 + 3.3333), elevations.Last());
            Assert.Equal(ProfileDrawer.FormatNumber(profile.TotalLength), Texts(layout, ProfileElementKind.DistanceLabel).Last());
        }

        private static string[] Texts(ProfileLayout layout, ProfileElementKind kind)
        {
            return layout.Labels.Where(l => l.Kind == kind).OrderBy(l => l.Position.X).Select(l => l.Text).ToArray();
        }

        private static void AssertPoint(double x, double y, PlanPoint actual)
        {
            Assert.Equal(x, actual.X, 9);
            Assert.Equal(y, actual.Y, 9);
        }

        private static IReadOnlyList<ProfilePoint> Segment(params double[] values)
        {
            var points = new List<ProfilePoint>();
            for (int i = 0; i < values.Length; i += 2)
            {
                points.Add(new ProfilePoint(values[i], values[i + 1]));
            }

            return points;
        }

        private static ProfileResult Profile(double totalLength, params IReadOnlyList<ProfilePoint>[] segments)
        {
            return new ProfileResult(totalLength, segments, segments.Sum(s => s.Count), 0, 2, 0);
        }
    }
}
