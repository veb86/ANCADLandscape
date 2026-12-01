using System;

namespace ANCADLandscape.Core
{
    /// <summary>
    /// Ожидаемая (пользовательская) ошибка построения профиля: трасса нулевой длины,
    /// трасса не проходит по поверхности, у поверхности нет граней и т.п.
    /// Сообщение выводится в командную строку как есть.
    /// </summary>
    [Serializable]
    public sealed class ProfileBuildException : Exception
    {
        public ProfileBuildException(string message)
            : base(message)
        {
        }

        public ProfileBuildException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
