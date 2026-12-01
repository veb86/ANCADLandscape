using System;
using System.Collections.Generic;
using ANCADLandscape.Core;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace ANCADLandscape
{
    /// <summary>
    /// Математический расчёт профиля высот.
    /// Эта часть класса зависит от API AutoCAD: чтение вершин и граней SubDMesh
    /// и преобразование трассы (Line, Polyline, Polyline3d) в последовательность 2D-точек на плоскости XY.
    /// </summary>
    public static partial class ProfileCalculator
    {
        /// <summary>
        /// Считывает вершины (SubDMesh.Vertices) и грани (SubDMesh.FaceArray) поверхности.
        /// Многоугольные грани разбиваются на треугольники.
        /// </summary>
        /// <param name="mesh">Поверхность, открытая на чтение.</param>
        /// <param name="vertices">Вершины поверхности в МСК (WCS).</param>
        /// <returns>Индексы треугольников — плоский список троек.</returns>
        /// <exception cref="ProfileBuildException">У поверхности нет граней.</exception>
        public static List<int> ReadSurface(SubDMesh mesh, out List<SurveyPoint> vertices)
        {
            if (mesh == null)
            {
                throw new ArgumentNullException(nameof(mesh));
            }

            vertices = new List<SurveyPoint>();
            foreach (Point3d point in mesh.Vertices)
            {
                vertices.Add(new SurveyPoint(point.X, point.Y, point.Z));
            }

            var faceArray = new List<int>();
            foreach (int value in mesh.FaceArray)
            {
                faceArray.Add(value);
            }

            List<int> triangles = TriangulateFaceArray(faceArray, vertices.Count);
            if (triangles.Count == 0)
            {
                throw new ProfileBuildException("У выбранной поверхности SubDMesh нет ни одной грани.");
            }

            return triangles;
        }

        /// <summary>
        /// Преобразует трассу в последовательность точек на плоскости XY (2D-проекция трассы в МСК).
        /// Дуговые сегменты полилинии (Bulge ≠ 0) аппроксимируются хордами с шагом <see cref="ArcChordStep"/>.
        /// </summary>
        /// <param name="transaction">Открытая транзакция (нужна для чтения вершин Polyline3d).</param>
        /// <param name="curve">Трасса: Line, Polyline или Polyline3d.</param>
        /// <exception cref="ProfileBuildException">Тип трассы не поддерживается.</exception>
        public static List<PlanPoint> ReadTrace(Transaction transaction, Curve curve)
        {
            if (transaction == null)
            {
                throw new ArgumentNullException(nameof(transaction));
            }

            if (curve == null)
            {
                throw new ArgumentNullException(nameof(curve));
            }

            var line = curve as Line;
            if (line != null)
            {
                return new List<PlanPoint> { ToPlan(line.StartPoint), ToPlan(line.EndPoint) };
            }

            var polyline = curve as Polyline;
            if (polyline != null)
            {
                return ReadPolyline(polyline);
            }

            var polyline3d = curve as Polyline3d;
            if (polyline3d != null)
            {
                return ReadPolyline3d(transaction, polyline3d);
            }

            throw new ProfileBuildException("Неподдерживаемый тип трассы: " + curve.GetType().Name + " (допустимы отрезок, полилиния и 3D-полилиния).");
        }

        /// <summary>
        /// Вершины 2D-полилинии. Координаты вершин и дуги вычисляются в системе координат объекта (ОСК),
        /// затем переводятся в МСК с учётом высоты (Elevation) и нормали (Normal) полилинии и проецируются на XY.
        /// </summary>
        private static List<PlanPoint> ReadPolyline(Polyline polyline)
        {
            Matrix3d toWorld = Matrix3d.PlaneToWorld(polyline.Normal);
            double elevation = polyline.Elevation;
            int count = polyline.NumberOfVertices;
            int segmentCount = polyline.Closed ? count : count - 1;

            var points = new List<PlanPoint>();
            if (count == 0)
            {
                return points;
            }

            points.Add(OcsToPlan(polyline.GetPoint2dAt(0), elevation, toWorld));
            for (int i = 0; i < segmentCount; i++)
            {
                Point2d start = polyline.GetPoint2dAt(i);
                Point2d end = polyline.GetPoint2dAt((i + 1) % count);
                double bulge = polyline.GetBulgeAt(i);

                if (bulge == 0.0)
                {
                    points.Add(OcsToPlan(end, elevation, toWorld));
                    continue;
                }

                List<PlanPoint> arc = ApproximateArc(new PlanPoint(start.X, start.Y), new PlanPoint(end.X, end.Y), bulge, ArcChordStep);
                foreach (PlanPoint p in arc)
                {
                    points.Add(OcsToPlan(new Point2d(p.X, p.Y), elevation, toWorld));
                }
            }

            return points;
        }

        /// <summary>
        /// Вершины 3D-полилинии (Z отбрасывается — расстояния считаются по 2D-проекции).
        /// Управляющие вершины сглаженной полилинии (ControlVertex) пропускаются: кривая проходит через
        /// обычные и вычисленные (FitVertex) вершины.
        /// </summary>
        private static List<PlanPoint> ReadPolyline3d(Transaction transaction, Polyline3d polyline)
        {
            var points = new List<PlanPoint>();
            foreach (ObjectId vertexId in polyline)
            {
                var vertex = (PolylineVertex3d)transaction.GetObject(vertexId, OpenMode.ForRead);
                if (vertex.VertexType == Vertex3dType.ControlVertex)
                {
                    continue;
                }

                points.Add(ToPlan(vertex.Position));
            }

            if (polyline.Closed && points.Count > 1)
            {
                points.Add(points[0]);
            }

            return points;
        }

        private static PlanPoint OcsToPlan(Point2d ocsPoint, double elevation, Matrix3d toWorld)
        {
            return ToPlan(new Point3d(ocsPoint.X, ocsPoint.Y, elevation).TransformBy(toWorld));
        }

        private static PlanPoint ToPlan(Point3d point)
        {
            return new PlanPoint(point.X, point.Y);
        }
    }
}
