# ANCADLandscape — ручная установка (AutoCAD 2020–2024)

Архив `ANCADLandscape-manual-install-v<версия>.zip` предназначен для установки **без инсталлятора
и без прав администратора**: все файлы размещаются только в профиле текущего пользователя
(`C:\Users\<имя>\AppData\Roaming`, он же `%APPDATA%`).

Плагин оформлен как пакет автозагрузки AutoCAD (`ANCADLandscape.bundle` с файлом `PackageContents.xml`),
поэтому после копирования в `%APPDATA%\Autodesk\ApplicationPlugins` он **загружается автоматически**
при каждом запуске AutoCAD — `NETLOAD` не нужен.

## Состав архива

| Путь в архиве | Назначение | Куда устанавливается |
| --- | --- | --- |
| `AppData\Roaming\Autodesk\ApplicationPlugins\ANCADLandscape.bundle\` | пакет для AutoCAD (`PackageContents.xml` + DLL) | `%APPDATA%\Autodesk\ApplicationPlugins\ANCADLandscape.bundle\` |
| `…\ANCADLandscape.bundle\Contents\AutoCAD2020-2024\ANCADLandscape.dll` | плагин для **AutoCAD 2020–2024** x64 | — |
| `…\ANCADLandscape.bundle\Contents\AutoCAD2020-2024\DelaunatorSharp.dll` | библиотека триангуляции (зависимость плагина) | — |
| `install.cmd` | копирует пакет в профиль пользователя | — |
| `uninstall.cmd` | удаляет пакет из профиля пользователя | — |
| `INSTALL.md` | эта инструкция | — |

Не перемещайте `ANCADLandscape.dll` отдельно от `DelaunatorSharp.dll`.

## 1. Распаковка

1. Закройте AutoCAD.
2. Если ранее плагин подключался вручную (`NETLOAD` из другой папки, строка в `acaddoc.lsp` и т. п.),
   уберите это подключение, чтобы AutoCAD не загрузил две копии плагина.
3. Windows может пометить скачанные файлы как полученные из интернета. Перед распаковкой
   откройте свойства ZIP-архива и установите флажок **«Разблокировать»**, иначе .NET может
   отказаться загружать DLL.
4. Распакуйте архив в любую временную папку.

## 2. Копирование файлов в профиль пользователя

**Вариант А — автоматически.** Запустите `install.cmd` двойным щелчком (права администратора
не нужны). Скрипт скопирует папку `ANCADLandscape.bundle` из архива в
`%APPDATA%\Autodesk\ApplicationPlugins` (файлы предыдущей версии будут заменены).

**Вариант Б — вручную.**

1. Нажмите `Win+R`, введите `%USERPROFILE%` и нажмите Enter — откроется `C:\Users\<имя>`.
2. Скопируйте туда папку `AppData` из архива и подтвердите слияние папок.

После копирования должны существовать файлы:

```text
%APPDATA%\Autodesk\ApplicationPlugins\ANCADLandscape.bundle\PackageContents.xml
%APPDATA%\Autodesk\ApplicationPlugins\ANCADLandscape.bundle\Contents\AutoCAD2020-2024\ANCADLandscape.dll
%APPDATA%\Autodesk\ApplicationPlugins\ANCADLandscape.bundle\Contents\AutoCAD2020-2024\DelaunatorSharp.dll
```

## 3. Запуск в AutoCAD 2020–2024

AutoCAD автоматически загружает пакеты из папки пользователя
`%APPDATA%\Autodesk\ApplicationPlugins`, поэтому достаточно запустить AutoCAD.

1. Запустите AutoCAD 2020, 2021, 2022, 2023 или 2024 (x64).
2. Если появится предупреждение безопасности о загрузке `ANCADLandscape.dll`, выберите
   **«Всегда загружать»** либо добавьте папку в доверенные пути (команда `OPTIONS` →
   «Файлы» → «Надёжные папки» или системная переменная `TRUSTEDPATHS`):

   ```text
   %APPDATA%\Autodesk\ApplicationPlugins\ANCADLandscape.bundle\...
   ```

3. Введите `BUILDTIN` (или `BUILDPROFILE`) в командной строке AutoCAD.

Если плагин не загрузился автоматически, выполните `NETLOAD` и выберите
`%APPDATA%\Autodesk\ApplicationPlugins\ANCADLandscape.bundle\Contents\AutoCAD2020-2024\ANCADLandscape.dll`.

Команды плагина (все — через командную строку AutoCAD):

| Команда | Назначение |
| --- | --- |
| `BUILDTIN` | построение TIN-поверхности (`SubDMesh`) по высотным отметкам `TEXT` / `MTEXT` |
| `BUILDPROFILE` | построение профиля высот поверхности (`SubDMesh`) вдоль трассы (`LINE` / `LWPOLYLINE` / `3DPOLY`) |

Подробное описание — в [README проекта](https://github.com/veb86/ANCADLandscape#readme).

## 4. Обновление

1. Закройте AutoCAD.
2. Распакуйте новую версию архива и повторите шаг 2 (`install.cmd` заменит файлы предыдущей версии).

## 5. Удаление

1. Закройте AutoCAD.
2. Запустите `uninstall.cmd` или удалите вручную папку:

   ```text
   %APPDATA%\Autodesk\ApplicationPlugins\ANCADLandscape.bundle
   ```
