using System;
using System.Collections.Generic;
using ANCADLandscape.Core;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace ANCADLandscape
{
    /// <summary>
    /// Отрисовка графика профиля.
    /// Эта часть класса зависит от API AutoCAD: создание полилиний профиля, осей, засечек, ординат
    /// и текстовых подписей (DBText) в текущем пространстве чертежа (CurrentSpaceId).
    /// Геометрия графика рассчитывается в файле ProfileDrawer.Layout.cs.
    /// </summary>
    public static partial class ProfileDrawer
    {
        /// <summary>
        /// Создаёт объекты графика в текущем пространстве чертежа.
        /// Локальные координаты графика откладываются от точки вставки вдоль осей текущей ПСК (UCS):
        /// X_чертежа = BasePoint.X + пикет, Y_чертежа = BasePoint.Y + (Z − условный горизонт) × масштаб.
        /// </summary>
        /// <param name="transaction">Открытая транзакция (фиксация выполняется вызывающим кодом).</param>
        /// <param name="database">База данных чертежа.</param>
        /// <param name="layout">Геометрия графика (результат <see cref="CreateLayout"/>).</param>
        /// <param name="basePoint">Точка вставки графика в координатах текущей ПСК.</param>
        /// <param name="ucsToWorld">Матрица перехода из текущей ПСК в МСК (Editor.CurrentUserCoordinateSystem).</param>
        /// <returns>Идентификаторы созданных объектов.</returns>
        public static List<ObjectId> Draw(
            Transaction transaction,
            Database database,
            ProfileLayout layout,
            Point3d basePoint,
            Matrix3d ucsToWorld)
        {
            if (transaction == null)
            {
                throw new ArgumentNullException(nameof(transaction));
            }

            if (database == null)
            {
                throw new ArgumentNullException(nameof(database));
            }

            if (layout == null)
            {
                throw new ArgumentNullException(nameof(layout));
            }

            var space = (BlockTableRecord)transaction.GetObject(database.CurrentSpaceId, OpenMode.ForWrite);
            var ids = new List<ObjectId>();

            // 1. Линии профиля (по одной полилинии на каждый непрерывный участок).
            foreach (IReadOnlyList<PlanPoint> profileLine in layout.ProfileLines)
            {
                if (profileLine.Count < 2)
                {
                    continue;
                }

                var polyline = new Polyline(profileLine.Count);
                polyline.SetDatabaseDefaults(database);
                for (int i = 0; i < profileLine.Count; i++)
                {
                    polyline.AddVertexAt(i, new Point2d(basePoint.X + profileLine[i].X, basePoint.Y + profileLine[i].Y), 0.0, 0.0, 0.0);
                }

                polyline.Elevation = basePoint.Z;
                ids.Add(Append(transaction, space, polyline, ucsToWorld));
            }

            // 2. Оси, засечки шкалы и ординаты.
            foreach (ProfileLine line in layout.Lines)
            {
                var entity = new Line(ToPoint(basePoint, line.Start), ToPoint(basePoint, line.End));
                entity.SetDatabaseDefaults(database);
                ids.Add(Append(transaction, space, entity, ucsToWorld));
            }

            // 3. Текстовые подписи.
            foreach (ProfileLabel label in layout.Labels)
            {
                Point3d position = ToPoint(basePoint, label.Position);
                var text = new DBText();
                text.SetDatabaseDefaults(database);
                text.TextString = label.Text;
                text.Height = layout.TextHeight;
                text.Rotation = label.Rotation;
                text.Position = position;
                text.HorizontalMode = ToHorizontalMode(label.Alignment);
                text.VerticalMode = TextVerticalMode.TextVerticalMid;
                text.AlignmentPoint = position;

                ids.Add(Append(transaction, space, text, ucsToWorld));

                // Пересчёт точки вставки по точке выравнивания (для выравнивания, отличного от «Влево»).
                text.AdjustAlignment(database);
            }

            return ids;
        }

        /// <summary>Переводит объект из ПСК в МСК и добавляет его в пространство чертежа.</summary>
        private static ObjectId Append(Transaction transaction, BlockTableRecord space, Entity entity, Matrix3d ucsToWorld)
        {
            entity.TransformBy(ucsToWorld);
            ObjectId id = space.AppendEntity(entity);
            transaction.AddNewlyCreatedDBObject(entity, true);
            return id;
        }

        private static Point3d ToPoint(Point3d basePoint, PlanPoint local)
        {
            return new Point3d(basePoint.X + local.X, basePoint.Y + local.Y, basePoint.Z);
        }

        private static TextHorizontalMode ToHorizontalMode(ProfileTextAlignment alignment)
        {
            switch (alignment)
            {
                case ProfileTextAlignment.MiddleCenter:
                    return TextHorizontalMode.TextCenter;
                case ProfileTextAlignment.MiddleRight:
                    return TextHorizontalMode.TextRight;
                default:
                    return TextHorizontalMode.TextLeft;
            }
        }
    }
}
