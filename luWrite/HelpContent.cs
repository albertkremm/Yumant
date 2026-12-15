namespace Yumant
{
    // Полный текст справки на двух языках. Язык выбирается в YumantLocalization.
    internal static class HelpContent
    {
        public static string Title
        {
            get { return YumantLocalization.IsEnglish ? "Yumant Help" : "Справка Yumant"; }
        }

        public static string Text
        {
            get
            {
                if (YumantLocalization.IsEnglish)
                {
                    return @"FEATURES

Markdown and TXT editor with automatic saving, backup creation and recovery of the last document.
Supports headings, bold and italic text, strikethrough, regular links and wiki-links [[...]].
The editor includes sentence focus, typewriter mode, a clock, a word counter and a file-goal indicator.
The Diary stores daily entries by date. The calendar, previews, anniversaries and statistics use the selected Diary folder.
The Index, Places and Profiles sections are suitable for reference notes and related materials.
Projects support nested folders and files, project properties, icons, goals, file ordering and TXT/DOCX export.
Notes are stored in the selected folder. Project notes in the editor sidebar are stored in the “Project Notes” subfolder and linked to their source project file.
The Graph displays connections between diary entries and wiki-links. Settings let you change the theme, accent color, font and interface options.

KEYBOARD SHORTCUTS

Ctrl + S — save the document.
Ctrl + D / Ctrl + L — switch between light and dark themes.
Ctrl + K — wrap the selected text in a wiki-link [[...]].
Ctrl + B — make the selected text bold (**...**).
Ctrl + I — make the selected text italic (*...*).
Ctrl + 1…Ctrl + 6 — apply heading level one through six.
Ctrl + T — turn Typewriter mode on or off.
Ctrl + Alt + Shift + F — turn Sentence Focus on or off.
Ctrl + Alt + Shift + C — show or hide the clock.
Ctrl + Alt + Shift + P — show or hide the file-goal indicator.
Ctrl + Alt + Shift + W — show or hide the word counter.

On the home page, the arrows switch sections, the calendar buttons change dates, and the refresh buttons rescan data.";
                }

                return @"ВОЗМОЖНОСТИ

Редактор Markdown и TXT с автоматическим сохранением, созданием резервных копий и восстановлением последнего документа.
Поддерживаются заголовки, жирный и курсивный текст, зачёркивание, обычные ссылки и wiki-ссылки [[...]].
В редакторе доступны фокус на предложении, режим печатной машинки, часы, счётчик слов и индикатор цели файла.
Дневник хранит ежедневные записи по датам; календарь, предпросмотр, годовщины и статистика используют выбранную папку дневника.
Разделы Index, Places и Profiles подходят для справочных заметок и связанных материалов.
Проекты поддерживают вложенные папки и файлы, свойства проекта, значки, цели, порядок файлов и экспорт в TXT/DOCX.
Заметки хранятся в выбранной папке; заметки из боковой панели редактора — в подпапке «Заметки из проектов» и связаны с исходным файлом проекта.
Граф показывает связи дневниковых записей и wiki-ссылок. Настройки позволяют менять тему, акцентный цвет, шрифт и параметры интерфейса.

СОЧЕТАНИЯ КЛАВИШ

Ctrl + S — сохранить документ.
Ctrl + D / Ctrl + L — переключить светлую и тёмную тему.
Ctrl + K — обернуть выделенный текст в wiki-ссылку [[...]].
Ctrl + B — выделенный текст сделать жирным (**...**).
Ctrl + I — выделенный текст сделать курсивным (*...*).
Ctrl + 1…Ctrl + 6 — назначить заголовок первого…шестого уровня.
Ctrl + T — включить или выключить режим печатной машинки.
Ctrl + Alt + Shift + F — включить или выключить фокус на предложении.
Ctrl + Alt + Shift + C — показать или скрыть часы.
Ctrl + Alt + Shift + P — показать или скрыть индикатор цели файла.
Ctrl + Alt + Shift + W — показать или скрыть счётчик слов.

На главной странице: стрелки перелистывают разделы, кнопки календаря переключают даты, а кнопки обновления запускают повторную проверку данных.";
            }
        }
    }
}
