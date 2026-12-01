using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ANCADLandscape.Core;
using Xunit;

namespace ANCADLandscape.Tests
{
    /// <summary>
    /// Сквозная проверка на точках тестового чертежа examples/sample-survey-points.dxf
    /// (коридорная съёмка вдоль изогнутой оси; файл .csv генерируется examples/generate_sample_dxf.py).
    /// </summary>
    public class SampleSurveyTests
    {
        private const double MaxEdgeLength = 15.0;

        [Fact]
        public void SampleSurvey_DeduplicatesAndFiltersLongBridgesOnConcaveSide()
        {
            List<SurveyPoint> points = LoadSample();
            Assert.Equal(206, points.Count);

            int duplicates;
            List<SurveyPoint> unique = TinSurfaceBuilder.Deduplicate(points, out duplicates);
            Assert.Equal(1, duplicates);
            Assert.Equal(205, unique.Count);
            // Сохраняется первая точка из группы дубликатов, а не поздний текст «999.99».
            Assert.DoesNotContain(unique, p => p.Z == 999.99);

            TinMeshData unlimited = TinSurfaceBuilder.Triangulate(unique, 0.0);
            TinMeshData limited = TinSurfaceBuilder.Triangulate(unique, MaxEdgeLength);

            // Без ограничения на вогнутой стороне коридора образуются длинные «перемычки».
            Assert.Contains(Edges(unlimited), length => length > 50.0);

            // С ограничением они отброшены, а все точки коридора остаются в поверхности.
            Assert.True(limited.FilteredLongEdgeTriangleCount > 0);
            Assert.All(Edges(limited), length => Assert.True(length <= MaxEdgeLength));
            Assert.Equal(205, limited.Vertices.Count);
            Assert.Equal(0, limited.RemovedUnusedVertexCount);
            // Коридор 41 поперечник × 5 точек: не меньше 40 × 4 ячеек по 2 треугольника
            // (на вогнутой стороне допустимы дополнительные короткие треугольники между соседними точками).
            Assert.InRange(limited.TriangleCount, 40 * 4 * 2, unlimited.TriangleCount - 1);
            Assert.Equal(unlimited.TriangleCount, limited.TriangleCount + limited.FilteredLongEdgeTriangleCount);
        }

        internal static List<SurveyPoint> LoadSample()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Data", "sample-survey-points.csv");
            return File.ReadAllLines(path)
                .Skip(1)
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .Select(line => line.Split(';').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray())
                .Select(v => new SurveyPoint(v[0], v[1], v[2]))
                .ToList();
        }

        private static IEnumerable<double> Edges(TinMeshData mesh)
        {
            for (int i = 0; i < mesh.TriangleIndices.Count; i += 3)
            {
                for (int k = 0; k < 3; k++)
                {
                    SurveyPoint a = mesh.Vertices[mesh.TriangleIndices[i + k]];
                    SurveyPoint b = mesh.Vertices[mesh.TriangleIndices[i + (k + 1) % 3]];
                    yield return Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
                }
            }
        }
    }
}
