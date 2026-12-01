using System.Collections.Generic;

namespace ANCADLandscape.Core
{
    /// <summary>Выравнивание текстовой подписи относительно точки привязки (по вертикали — всегда по середине).</summary>
    public enum ProfileTextAlignment
    {
        /// <summary>Текст начинается в точке привязки.</summary>
        MiddleLeft,

        /// <summary>Текст центрирован по точке привязки.</summary>
        MiddleCenter,

        /// <summary>Текст заканчивается в точке привязки.</summary>
        MiddleRight,
    }

    /// <summary>Назначение элемента графика (используется для проверки и при необходимости — для раскладки по слоям).</summary>
    public enum ProfileElementKind
    {
        /// <summary>Горизонтальная ось X — линия условного горизонта.</summary>
        AxisX,

        /// <summary>Вертикальная ось Y.</summary>
        AxisY,

        /// <summary>Засечка шкалы отметок на оси Y.</summary>
        AxisYTick,

        /// <summary>Ордината — вертикальная линия от оси X до профиля в характерной точке.</summary>
        Ordinate,

        /// <summary>Подпись условного горизонта у основания оси Y.</summary>
        DatumLabel,

        /// <summary>Подпись отметки на шкале оси Y.</summary>
        AxisYLabel,

        /// <summary>Подпись абсолютной отметки Z над точкой профиля.</summary>
        ElevationLabel,

        /// <summary>Подпись расстояния X (пикета) под осью X.</summary>
        DistanceLabel,
    }

    /// <summary>Отрезок графика в локальных координатах (начало — точка вставки графика).</summary>
    public sealed class ProfileLine
    {
        public ProfileLine(ProfileElementKind kind, PlanPoint start, PlanPoint end)
        {
            Kind = kind;
            Start = start;
            End = end;
        }

        public ProfileElementKind Kind { get; }

        public PlanPoint Start { get; }

        public PlanPoint End { get; }
    }

    /// <summary>Однострочная подпись графика в локальных координатах.</summary>
    public sealed class ProfileLabel
    {
        public ProfileLabel(ProfileElementKind kind, string text, PlanPoint position, double rotation, ProfileTextAlignment alignment)
        {
            Kind = kind;
            Text = text;
            Position = position;
            Rotation = rotation;
            Alignment = alignment;
        }

        public ProfileElementKind Kind { get; }

        public string Text { get; }

        /// <summary>Точка привязки текста.</summary>
        public PlanPoint Position { get; }

        /// <summary>Угол поворота текста в радианах (0 — горизонтально, π/2 — снизу вверх).</summary>
        public double Rotation { get; }

        public ProfileTextAlignment Alignment { get; }
    }

    /// <summary>
    /// Геометрия графика профиля в локальных координатах: X — пикет, Y — (Z − условный горизонт) × вертикальный масштаб.
    /// Начало координат (0, 0) совпадает с точкой вставки графика. Не зависит от API AutoCAD.
    /// </summary>
    public sealed class ProfileLayout
    {
        public ProfileLayout(
            IReadOnlyList<IReadOnlyList<PlanPoint>> profileLines,
            IReadOnlyList<ProfileLine> lines,
            IReadOnlyList<ProfileLabel> labels,
            double textHeight,
            double datum,
            double verticalScale)
        {
            ProfileLines = profileLines;
            Lines = lines;
            Labels = labels;
            TextHeight = textHeight;
            Datum = datum;
            VerticalScale = verticalScale;
        }

        /// <summary>Линии профиля — по одной полилинии на каждый непрерывный участок.</summary>
        public IReadOnlyList<IReadOnlyList<PlanPoint>> ProfileLines { get; }

        /// <summary>Оси, засечки и ординаты.</summary>
        public IReadOnlyList<ProfileLine> Lines { get; }

        /// <summary>Текстовые подписи.</summary>
        public IReadOnlyList<ProfileLabel> Labels { get; }

        /// <summary>Высота текста подписей.</summary>
        public double TextHeight { get; }

        /// <summary>Условный горизонт (отметка, соответствующая оси X).</summary>
        public double Datum { get; }

        /// <summary>Вертикальный масштаб (коэффициент растяжения по оси Y).</summary>
        public double VerticalScale { get; }
    }
}
