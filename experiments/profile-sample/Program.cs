using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ANCADLandscape;
using ANCADLandscape.Core;

// Печатает статистику BUILDPROFILE для трёх трасс со слоя «ТРАССЫ» тестового чертежа.
string csv = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "examples", "sample-survey-points.csv");
var points = File.ReadAllLines(csv).Skip(1).Where(l => l.Length > 0)
    .Select(l => l.Split(';').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray())
    .Select(v => new SurveyPoint(v[0], v[1], v[2])).ToList();
TinMeshData mesh = TinSurfaceBuilder.Triangulate(TinSurfaceBuilder.Deduplicate(points, out _), 15.0);

PlanPoint Axis(double s, double offset)
{
    double a = s / 400.0;
    return new PlanPoint(452000 + 400 * Math.Sin(a) - Math.Sin(a) * offset, 7301000 + 400 * (1 - Math.Cos(a)) + Math.Cos(a) * offset);
}

var axis = new List<PlanPoint> { Axis(0, 0) };
axis.AddRange(ProfileCalculator.ApproximateArc(Axis(0, 0), Axis(400, 0), Math.Tan(0.25), ProfileCalculator.ArcChordStep));
var traces = new (string Name, List<PlanPoint> Trace)[]
{
    ("Полилиния по оси (дуга)", axis),
    ("Отрезок-хорда", new List<PlanPoint> { Axis(5, 0), Axis(390, 0) }),
    ("3D-полилиния поперёк", new List<PlanPoint> { Axis(200, -15), Axis(200, 0), Axis(200, 15) }),
};

string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
foreach (var (name, trace) in traces)
{
    ProfileResult p = ProfileCalculator.Calculate(mesh.Vertices, mesh.TriangleIndices, trace);
    ProfileLayout layout = ProfileDrawer.CreateLayout(p, 10.0);
    Console.WriteLine($"--- {name} ---");
    Console.WriteLine($"Общая длина трассы: {F(p.TotalLength)}");
    Console.WriteLine($"Минимальная отметка: {F(p.MinElevation)}");
    Console.WriteLine($"Максимальная отметка: {F(p.MaxElevation)}");
    Console.WriteLine($"Перепад высот: {F(p.ElevationRange)}");
    Console.WriteLine($"Условный горизонт: {F(p.Datum)}");
    Console.WriteLine($"Характерных пикетов: {p.StationCount}; точек профиля: {p.PointCount}; участков профиля: {p.Segments.Count}");
    if (p.CoveredLength < p.TotalLength - 1e-3)
    {
        Console.WriteLine($"Вне граней поверхности: {F(p.TotalLength - p.CoveredLength)}");
    }

    Console.WriteLine($"Высота текста: {F(layout.TextHeight)}; подписи: " +
        string.Join(", ", layout.Labels.Where(l => l.Kind == ProfileElementKind.DistanceLabel).Select(l => l.Text)));
}
