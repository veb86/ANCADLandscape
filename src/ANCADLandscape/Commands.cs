using System;
using System.Collections.Generic;
using System.Globalization;
using ANCADLandscape.Core;
using ANCADLandscape.Extractors;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using AcApplication = Autodesk.AutoCAD.ApplicationServices.Core.Application;

// Явно указываем класс команд — AutoCAD не будет сканировать остальные типы сборки при NETLOAD.
[assembly: CommandClass(typeof(ANCADLandscape.Commands))]

namespace ANCADLandscape
{
    /// <summary>
    /// Регистрация команд плагина и диалог с пользователем через командную строку AutoCAD:
    /// BUILDTIN — построение TIN-поверхности (SubDMesh) по высотным отметкам;
    /// BUILDPROFILE — построение графика (профиля) высот поверхности SubDMesh по трассе.
    /// </summary>
    public class Commands
    {
        /// <summary>Группа команд плагина.</summary>
        private const string CommandGroup = "ANCADLandscape";

        /// <summary>Имя команды построения TIN-поверхности.</summary>
        private const string BuildTinCommand = "BUILDTIN";

        /// <summary>Имя команды построения профиля высот.</summary>
        private const string BuildProfileCommand = "BUILDPROFILE";

        /// <summary>Вертикальный масштаб профиля по умолчанию.</summary>
        private const double DefaultVerticalScale = 1.0;

        /// <summary>Последняя введённая максимальная длина ребра — предлагается по умолчанию при следующем запуске.</summary>
        private static double _lastMaxEdgeLength;

        /// <summary>
        /// Команда BUILDTIN: построение TIN-поверхности (SubDMesh) по высотным отметкам (TEXT, MTEXT).
        /// Поддерживает предварительный выбор объектов (PICKFIRST).
        /// </summary>
        [CommandMethod(CommandGroup, "BUILDTIN", CommandFlags.Modal | CommandFlags.UsePickSet)]
        public void BuildTin()
        {
            Document document = AcApplication.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return;
            }

            Editor editor = document.Editor;

            try
            {
                RunBuildTin(document);
            }
            catch (TinBuildException ex)
            {
                editor.WriteMessage("\nBUILDTIN: {0}", ex.Message);
            }
            catch (Autodesk.AutoCAD.Runtime.Exception ex)
            {
                // Ошибки API AutoCAD (например, отказ SubDMesh принять геометрию) не должны «ронять» команду.
                editor.WriteMessage("\nBUILDTIN: ошибка AutoCAD ({0}): {1}", ex.ErrorStatus, ex.Message);
            }
            catch (System.Exception ex)
            {
                editor.WriteMessage("\nBUILDTIN: непредвиденная ошибка: {0}", ex.Message);
            }
        }

        /// <summary>Основной сценарий команды BUILDTIN.</summary>
        private static void RunBuildTin(Document document)
        {
            Editor editor = document.Editor;
            Database database = document.Database;
            PointExtractorRegistry registry = PointExtractorRegistry.CreateDefault();

            // 1. Выбор объектов.
            var selectionOptions = new PromptSelectionOptions
            {
                MessageForAdding = "\nВыберите тексты с высотными отметками (TEXT, MTEXT): ",
                MessageForRemoval = "\nУдалите объекты из набора: ",
            };

            PromptSelectionResult selection = editor.GetSelection(selectionOptions, registry.CreateSelectionFilter());
            if (selection.Status != PromptStatus.OK)
            {
                WriteCancelled(editor, BuildTinCommand, selection.Status, "не выбрано ни одного текста с отметкой");
                return;
            }

            // 2. Извлечение точек из выбранных объектов.
            PointExtractionResult extraction;
            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                extraction = registry.Extract(transaction, selection.Value.GetObjectIds());
                transaction.Commit();
            }

            int duplicateCount;
            var uniquePoints = TinSurfaceBuilder.Deduplicate(extraction.Points, out duplicateCount);

            editor.WriteMessage(
                "\nРаспознано точек: {0}; пропущено некорректных текстов: {1}; дубликатов в плане: {2}; уникальных точек: {3}.",
                extraction.Points.Count,
                extraction.InvalidCount,
                duplicateCount,
                uniquePoints.Count);

            // 3. Проверка количества точек.
            if (uniquePoints.Count < TinSurfaceBuilder.MinimumPointCount)
            {
                editor.WriteMessage(
                    "\nПредупреждение: для построения поверхности нужно не менее {0} уникальных точек. Команда прервана.",
                    TinSurfaceBuilder.MinimumPointCount);
                return;
            }

            // 4. Запрос максимальной длины ребра треугольника.
            var lengthOptions = new PromptDoubleOptions("\nУкажите максимальную длину ребра треугольника (0 — без ограничения)")
            {
                AllowNegative = false,
                AllowZero = true,
                AllowNone = true,
                DefaultValue = _lastMaxEdgeLength,
                UseDefaultValue = true,
            };

            PromptDoubleResult lengthResult = editor.GetDouble(lengthOptions);
            double maxEdgeLength;
            if (lengthResult.Status == PromptStatus.OK)
            {
                maxEdgeLength = lengthResult.Value;
            }
            else if (lengthResult.Status == PromptStatus.None)
            {
                // Нажат Enter без ввода — используем значение по умолчанию.
                maxEdgeLength = _lastMaxEdgeLength;
            }
            else
            {
                WriteCancelled(editor, BuildTinCommand, lengthResult.Status, "максимальная длина ребра не указана");
                return;
            }

            _lastMaxEdgeLength = maxEdgeLength;

            // 5. Триангуляция и фильтрация длинных рёбер.
            TinMeshData meshData = TinSurfaceBuilder.Triangulate(uniquePoints, maxEdgeLength);
            if (meshData.TriangleCount == 0)
            {
                editor.WriteMessage(
                    "\nПредупреждение: после фильтрации не осталось ни одного треугольника (отброшено длинных граней: {0}). " +
                    "Увеличьте максимальную длину ребра. Поверхность не построена.",
                    meshData.FilteredLongEdgeTriangleCount);
                return;
            }

            // 6. Построение SubDMesh в текущем пространстве.
            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                TinSurfaceBuilder.CreateSubDMesh(transaction, database, meshData);
                transaction.Commit();
            }

            // 7. Итоговый отчёт.
            editor.WriteMessage("\n--- BUILDTIN: поверхность построена ---");
            editor.WriteMessage("\nРаспознано точек: {0}", extraction.Points.Count);
            editor.WriteMessage("\nПропущено некорректных текстов: {0}", extraction.InvalidCount);
            if (extraction.UnsupportedCount > 0)
            {
                editor.WriteMessage("\nПропущено объектов неподдерживаемого типа: {0}", extraction.UnsupportedCount);
            }

            editor.WriteMessage("\nДубликатов в плане (отброшено): {0}", duplicateCount);
            editor.WriteMessage("\nВершин в поверхности: {0}", meshData.Vertices.Count);
            editor.WriteMessage("\nПостроено треугольников: {0}", meshData.TriangleCount);
            editor.WriteMessage(
                "\nОтфильтровано длинных граней: {0} (максимальная длина ребра: {1})",
                meshData.FilteredLongEdgeTriangleCount,
                maxEdgeLength > 0.0 ? maxEdgeLength.ToString("0.###", CultureInfo.InvariantCulture) : "без ограничения");
            if (meshData.DegenerateTriangleCount > 0)
            {
                editor.WriteMessage("\nОтброшено вырожденных треугольников: {0}", meshData.DegenerateTriangleCount);
            }

            if (meshData.RemovedUnusedVertexCount > 0)
            {
                editor.WriteMessage("\nУдалено «висячих» вершин: {0}", meshData.RemovedUnusedVertexCount);
            }

            editor.WriteMessage("\n");
        }

        /// <summary>
        /// Команда BUILDPROFILE: построение графика (профиля) высот поверхности SubDMesh по трассе
        /// (отрезок, полилиния или 3D-полилиния). Ось X графика — горизонтальное проложение от начала трассы,
        /// ось Y — отметка поверхности относительно условного горизонта с заданным вертикальным масштабом.
        /// </summary>
        [CommandMethod(CommandGroup, "BUILDPROFILE", CommandFlags.Modal)]
        public void BuildProfile()
        {
            Document document = AcApplication.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return;
            }

            Editor editor = document.Editor;

            try
            {
                RunBuildProfile(document);
            }
            catch (ProfileBuildException ex)
            {
                editor.WriteMessage("\nBUILDPROFILE: {0}", ex.Message);
            }
            catch (Autodesk.AutoCAD.Runtime.Exception ex)
            {
                editor.WriteMessage("\nBUILDPROFILE: ошибка AutoCAD ({0}): {1}", ex.ErrorStatus, ex.Message);
            }
            catch (System.Exception ex)
            {
                editor.WriteMessage("\nBUILDPROFILE: непредвиденная ошибка: {0}", ex.Message);
            }
        }

        /// <summary>Основной сценарий команды BUILDPROFILE.</summary>
        private static void RunBuildProfile(Document document)
        {
            Editor editor = document.Editor;
            Database database = document.Database;

            // 1. Выбор поверхности: допускается только SubDMesh, при выборе другого объекта
            //    AutoCAD выводит сообщение об ошибке и повторяет запрос.
            var surfaceOptions = new PromptEntityOptions("\nВыберите поверхность (SubDMesh): ");
            surfaceOptions.SetRejectMessage("\nОшибка: выбранный объект не является поверхностью SubDMesh. Повторите выбор.");
            surfaceOptions.AddAllowedClass(typeof(SubDMesh), true);

            PromptEntityResult surfaceResult = editor.GetEntity(surfaceOptions);
            if (surfaceResult.Status != PromptStatus.OK)
            {
                WriteCancelled(editor, BuildProfileCommand, surfaceResult.Status, "поверхность не выбрана");
                return;
            }

            // 2. Выбор трассы: отрезок, 2D-полилиния или 3D-полилиния.
            var traceOptions = new PromptEntityOptions("\nВыберите трассу (отрезок, полилинию или 3D-полилинию): ");
            traceOptions.SetRejectMessage("\nОшибка: трассой может быть только отрезок, полилиния или 3D-полилиния. Повторите выбор.");
            traceOptions.AddAllowedClass(typeof(Line), true);
            traceOptions.AddAllowedClass(typeof(Polyline), true);
            traceOptions.AddAllowedClass(typeof(Polyline3d), true);

            PromptEntityResult traceResult = editor.GetEntity(traceOptions);
            if (traceResult.Status != PromptStatus.OK)
            {
                WriteCancelled(editor, BuildProfileCommand, traceResult.Status, "трасса не выбрана");
                return;
            }

            // 3. Чтение поверхности и трассы, расчёт профиля (до запроса точки вставки, чтобы сразу
            //    сообщить, если трасса не проходит по поверхности).
            List<SurveyPoint> vertices;
            List<int> triangles;
            List<PlanPoint> trace;
            int smoothLevel;
            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                var mesh = (SubDMesh)transaction.GetObject(surfaceResult.ObjectId, OpenMode.ForRead);
                smoothLevel = mesh.SmoothLevel;
                triangles = ProfileCalculator.ReadSurface(mesh, out vertices);

                var curve = (Curve)transaction.GetObject(traceResult.ObjectId, OpenMode.ForRead);
                trace = ProfileCalculator.ReadTrace(transaction, curve);
                transaction.Commit();
            }

            if (smoothLevel > 0)
            {
                editor.WriteMessage(
                    "\nПредупреждение: уровень сглаживания поверхности {0}; профиль строится по исходным (несглаженным) граням.",
                    smoothLevel);
            }

            ProfileResult profile = ProfileCalculator.Calculate(vertices, triangles, trace);

            // 4. Точка вставки графика — начало координат (0, 0) локальной системы графика.
            var pointOptions = new PromptPointOptions("\nУкажите точку вставки графика (начало координат профиля): ");
            PromptPointResult pointResult = editor.GetPoint(pointOptions);
            if (pointResult.Status != PromptStatus.OK)
            {
                WriteCancelled(editor, BuildProfileCommand, pointResult.Status, "точка вставки не указана");
                return;
            }

            // 5. Вертикальный масштаб (коэффициент растяжения по оси Y), значения <= 0 запрещены.
            var scaleOptions = new PromptDoubleOptions("\nУкажите вертикальный масштаб (коэффициент растяжения по оси Y)")
            {
                AllowNegative = false,
                AllowZero = false,
                AllowNone = true,
                DefaultValue = DefaultVerticalScale,
                UseDefaultValue = true,
            };

            PromptDoubleResult scaleResult = editor.GetDouble(scaleOptions);
            double verticalScale;
            if (scaleResult.Status == PromptStatus.OK)
            {
                verticalScale = scaleResult.Value;
            }
            else if (scaleResult.Status == PromptStatus.None)
            {
                // Нажат Enter без ввода — используем значение по умолчанию.
                verticalScale = DefaultVerticalScale;
            }
            else
            {
                WriteCancelled(editor, BuildProfileCommand, scaleResult.Status, "вертикальный масштаб не указан");
                return;
            }

            // 6. Отрисовка графика в текущем пространстве.
            ProfileLayout layout = ProfileDrawer.CreateLayout(profile, verticalScale);
            Matrix3d ucsToWorld = editor.CurrentUserCoordinateSystem;
            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                ProfileDrawer.Draw(transaction, database, layout, pointResult.Value, ucsToWorld);
                transaction.Commit();
            }

            // 7. Статистика.
            editor.WriteMessage("\n--- BUILDPROFILE: профиль построен ---");
            editor.WriteMessage("\nОбщая длина трассы: {0}", FormatValue(profile.TotalLength));
            editor.WriteMessage("\nМинимальная отметка: {0}", FormatValue(profile.MinElevation));
            editor.WriteMessage("\nМаксимальная отметка: {0}", FormatValue(profile.MaxElevation));
            editor.WriteMessage("\nПерепад высот: {0}", FormatValue(profile.ElevationRange));
            editor.WriteMessage("\nУсловный горизонт: {0}", FormatValue(profile.Datum));
            editor.WriteMessage("\nВертикальный масштаб: {0}", FormatValue(verticalScale));
            editor.WriteMessage(
                "\nХарактерных пикетов: {0}; точек профиля: {1}; участков профиля: {2}",
                profile.StationCount,
                profile.PointCount,
                profile.Segments.Count);
            if (profile.Segments.Count > 1 || profile.CoveredLength < profile.TotalLength - 1e-3)
            {
                editor.WriteMessage(
                    "\nТрасса проходит вне граней поверхности на участках общей длиной {0} — профиль разбит на отдельные полилинии.",
                    FormatValue(Math.Max(0.0, profile.TotalLength - profile.CoveredLength)));
            }

            editor.WriteMessage("\n");
        }

        /// <summary>Форматирование числа для отчёта в командной строке.</summary>
        private static string FormatValue(double value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        /// <summary>Сообщение об отмене ввода пользователем (Esc) или о неуспешном запросе.</summary>
        /// <param name="editor">Редактор документа.</param>
        /// <param name="command">Имя команды для префикса сообщения.</param>
        /// <param name="status">Статус запроса.</param>
        /// <param name="reason">Пояснение для случаев, отличных от отмены (Esc).</param>
        private static void WriteCancelled(Editor editor, string command, PromptStatus status, string reason)
        {
            if (status == PromptStatus.Cancel)
            {
                editor.WriteMessage("\n{0}: команда отменена пользователем.", command);
            }
            else
            {
                editor.WriteMessage("\n{0}: {1} ({2}). Команда прервана.", command, reason, status);
            }
        }
    }
}
