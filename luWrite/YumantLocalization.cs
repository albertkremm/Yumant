using System;
using System.Collections.Generic;
using System.Globalization;
using Windows.ApplicationModel;
using Windows.Globalization;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;

namespace Yumant
{
    /// <summary>
    /// Lightweight runtime localization for the Windows 8.1 / Windows RT 8.1 UI.
    /// Russian remains the source language; English is selected explicitly by the
    /// user or automatically when the system language is not Russian.
    /// </summary>
    internal static class YumantLocalization
    {
        private const string SettingKey = "Yumant_Language";
        private static readonly Dictionary<string, string> RussianToEnglish = CreateDictionary();
        private static readonly Dictionary<string, string> EnglishToRussian = CreateReverseDictionary();
        private static readonly List<string> RussianTranslationKeys = CreateSortedKeys(RussianToEnglish);
        private static readonly List<string> EnglishTranslationKeys = CreateSortedKeys(EnglishToRussian);
        private static bool initialized;
        private static string language = "ru";

        public static string Language { get { EnsureInitialized(); return language; } }
        public static bool IsEnglish { get { return String.Equals(Language, "en", StringComparison.OrdinalIgnoreCase); } }
        public static string CultureName { get { return IsEnglish ? "en-US" : "ru-RU"; } }

        public static void Initialize()
        {
            if (initialized) return;
            initialized = true;

            string saved = null;
            try
            {
                object value = ApplicationData.Current.LocalSettings.Values[SettingKey];
                if (value != null) saved = value.ToString();
            }
            catch { }

            if (String.Equals(saved, "ru", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(saved, "en", StringComparison.OrdinalIgnoreCase))
            {
                language = saved.ToLowerInvariant();
            }
            else
            {
                language = IsSystemRussian() ? "ru" : "en";
            }

            ApplyCulture();
        }

        private static void EnsureInitialized()
        {
            if (!initialized) Initialize();
        }

        private static bool IsSystemRussian()
        {
            try
            {
                IReadOnlyList<string> languages = Windows.System.UserProfile.GlobalizationPreferences.Languages;
                if (languages != null && languages.Count > 0)
                    return languages[0].StartsWith("ru", StringComparison.OrdinalIgnoreCase);
            }
            catch { }
            try
            {
                return CultureInfo.CurrentUICulture.Name.StartsWith("ru", StringComparison.OrdinalIgnoreCase);
            }
            catch { }
            return false;
        }

        public static bool SetLanguage(string value)
        {
            EnsureInitialized();
            if (!String.Equals(value, "ru", StringComparison.OrdinalIgnoreCase) &&
                !String.Equals(value, "en", StringComparison.OrdinalIgnoreCase))
                return false;

            language = value.ToLowerInvariant();
            try { ApplicationData.Current.LocalSettings.Values[SettingKey] = language; }
            catch { }
            ApplyCulture();
            return true;
        }

        private static void ApplyCulture()
        {
            string cultureName = language == "en" ? "en-US" : "ru-RU";
            try
            {
                // Windows RT 8.1 Store apps use the WinRT language override
                // instead of changing the managed thread culture.
                ApplicationLanguages.PrimaryLanguageOverride = cultureName;
            }
            catch { }
            try
            {
                Frame frame = Window.Current == null ? null : Window.Current.Content as Frame;
                if (frame != null) frame.Language = cultureName;
            }
            catch { }
        }

        public static string T(string value)
        {
            EnsureInitialized();
            if (String.IsNullOrEmpty(value)) return value;

            string translated;
            if (language == "en")
            {
                if (RussianToEnglish.TryGetValue(value, out translated)) return translated;
                return TranslateFragments(value, RussianToEnglish, RussianTranslationKeys);
            }

            if (EnglishToRussian.TryGetValue(value, out translated)) return translated;
            return TranslateFragments(value, EnglishToRussian, EnglishTranslationKeys);
        }

        private static string TranslateExact(string value)
        {
            if (String.IsNullOrEmpty(value)) return value;
            string translated;
            if (language == "en")
                return RussianToEnglish.TryGetValue(value, out translated) ? translated : value;
            return EnglishToRussian.TryGetValue(value, out translated) ? translated : value;
        }

        private static List<string> CreateSortedKeys(Dictionary<string, string> map)
        {
            List<string> keys = new List<string>(map.Keys);
            keys.Sort(delegate(string a, string b) { return b.Length.CompareTo(a.Length); });
            return keys;
        }

        private static string TranslateFragments(string value, Dictionary<string, string> map, List<string> keys)
        {
            string result = value;
            foreach (string key in keys)
            {
                if (key.Length < 5 || result.IndexOf(key, StringComparison.Ordinal) < 0) continue;
                result = result.Replace(key, map[key]);
            }
            return result;
        }

        public static void TranslateVisualTree(DependencyObject root)
        {
            EnsureInitialized();
            if (root == null) return;
            TranslateNode(root);
        }

        private static void TranslateNode(DependencyObject element)
        {
            if (element == null) return;

            TextBlock textBlock = element as TextBlock;
            if (textBlock != null)
                textBlock.Text = TranslateExact(textBlock.Text);

            TextBox textBox = element as TextBox;
            if (textBox != null)
                textBox.PlaceholderText = TranslateExact(textBox.PlaceholderText);

            PasswordBox passwordBox = element as PasswordBox;
            if (passwordBox != null)
                passwordBox.PlaceholderText = TranslateExact(passwordBox.PlaceholderText);

            AppBarButton appBarButton = element as AppBarButton;
            if (appBarButton != null && appBarButton.Label is string)
                appBarButton.Label = TranslateExact((string)appBarButton.Label);

            AppBarToggleButton appBarToggleButton = element as AppBarToggleButton;
            if (appBarToggleButton != null && appBarToggleButton.Label is string)
                appBarToggleButton.Label = TranslateExact((string)appBarToggleButton.Label);

            ToggleSwitch toggle = element as ToggleSwitch;
            if (toggle != null && toggle.Header is string)
                toggle.Header = TranslateExact((string)toggle.Header);

            // Category tab captions are Button.Content strings and are translated
            // by the ContentControl block below.

            ContentControl contentControl = element as ContentControl;
            if (contentControl != null && contentControl.Content is string)
                contentControl.Content = TranslateExact((string)contentControl.Content);

            ItemsControl itemsControl = element as ItemsControl;
            if (itemsControl != null)
            {
                foreach (object item in itemsControl.Items)
                {
                    DependencyObject itemObject = item as DependencyObject;
                    if (itemObject != null) TranslateNode(itemObject);
                }
            }

            object toolTip = ToolTipService.GetToolTip(element);
            if (toolTip is string)
                ToolTipService.SetToolTip(element, TranslateExact((string)toolTip));

            string automationName = AutomationProperties.GetName(element);
            if (!String.IsNullOrEmpty(automationName))
                AutomationProperties.SetName(element, TranslateExact(automationName));

            int children = Windows.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(element);
            for (int i = 0; i < children; i++)
                TranslateNode(Windows.UI.Xaml.Media.VisualTreeHelper.GetChild(element, i));
        }

        private static Dictionary<string, string> CreateDictionary()
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.Ordinal);
            string[] pairs = new string[]
            {
                "Отмена", "Cancel",
                "Общие", "General",
                "Редактор", "Editor",
                "Главная", "Home",
                "Хранилище", "Storage",
                "Сброс", "Reset",
                "Сбросить", "Reset",
                "Общие настройки", "General settings",
                "Настройки редактора", "Editor settings",
                "Главная страница", "Home screen",
                "Хранилище и резервное копирование", "Storage and backups",
                "Обслуживание", "Maintenance",
                "Язык приложения, тема оформления и акцентный цвет.", "Application language, theme and accent color.",
                "Язык приложения, единая тема оформления и акцентный цвет.", "Application language, shared theme and accent color.",
                "Шрифт, размер текста, ширина области редактирования и поведение Markdown.", "Font, text size, editor width and Markdown behavior.",
                "Шрифт, разбиение документа, счётчики и поведение редактора.", "Font, document pagination, counters and editor behavior.",
                "Ежедневная цель, видимость плиток и порядок разделов.", "Daily goal, tile visibility and section order.",
                "Расположение библиотеки, папки дневника и резервные копии WebDAV.", "Library location, diary folder and WebDAV backups.",
                "При смене папки будет выполнено полное сканирование новой библиотеки. Документы из прежнего хранилища останутся в прежней папке и автоматически не копируются.", "Changing the folder performs a full scan of the new library. Documents in the previous storage folder remain there and are not copied automatically.",
                "Сброс программы", "Reset application",
                "Сбросить программу", "Reset application",
                "Сбросит настройки, выбранные папки, служебные индексы и историю статистики. Документы дневника, проекты, заметки и резервные копии на диске не удаляются. После сброса Yumant закроется; при следующем запуске потребуется выбрать хранилище заново.", "This resets settings, selected folders, service indexes and statistics history. Diary entries, projects, notes and disk backups will not be deleted. Yumant will close; select a storage folder again at the next launch.",
                "Сбросить настройки и служебные данные программы", "Reset application settings and service data",
                "Сохранить", "Save",
                "Сохранить как", "Save as",
                "Сохранено: ", "Saved: ",
                "Сохранено. Копия: ", "Saved. Backup: ",
                "Сохранение...", "Saving...",
                "Сохранить документ", "Save document",
                "Сохранить ежедневную цель", "Save daily goal",
                "Создать", "Create",
                "Создать проект", "Create project",
                "Создать заметку", "Create note",
                "Создать новую заметку", "Create a new note",
                "Новая заметка", "New note",
                "Новая папка", "New folder",
                "Создать папку", "Create folder",
                "Создать папку внутри", "Create folder inside",
                "Создать файл", "Create file",
                "Новый файл", "New file",
                "Новый файл в корне", "New file in root",
                "Новый проект", "New project",
                "Новый документ", "New document",
                "Открыть", "Open",
                "Открыть файл", "Open file",
                "Открыть заметку", "Open note",
                "Открыть существующую заметку", "Open an existing note",
                "Открыть GitHub Yumant", "Open Yumant on GitHub",
                "Открыть список разделов", "Open section list",
                "Открыть запись", "Open entry",
                "Открыть запись за ", "Open entry for ",
                "Открыть или создать запись", "Open or create entry",
                "Открыть дневник", "Open diary",
                "Открыть дневник за сегодня", "Open today's diary entry",
                "Открыть файл...", "Open file...",
                "Домой", "Home",
                "Назад", "Back",
                "Закрыть", "Close",
                "Закрыть настройки", "Close settings",
                "Закрыть структуру документа", "Close document outline",
                "Закрыть панель команд", "Close command bar",
                "Удалить", "Delete",
                "Удалить папку", "Delete folder",
                "Удалить файл", "Delete file",
                "Переименовать", "Rename",
                "Переименовать папку", "Rename folder",
                "Переименовать файл", "Rename file",
                "Переименовать заметку", "Rename note",
                "Переместить выше", "Move up",
                "Переместить ниже", "Move down",
                "Применить", "Apply",
                "Подтвердить", "Confirm",
                "Продолжить", "Continue",
                "Восстановить", "Restore",
                "Восстановить черновик", "Restore draft",
                "Экспорт", "Export",
                "Экспорт проекта", "Export project",
                "Поделиться", "Share",
                "Параметры", "Settings",
                "Настройки графа", "Graph settings",
                "Справка", "Help",
                "Справка Yumant", "Yumant Help",
                "О программе", "About",
                "О Yumant", "About Yumant",
                "Дневник", "Diary",
                "Проекты", "Projects",
                "Заметки", "Notes",
                "Заметки из проектов", "Project notes",
                "Заметки к Проектам", "Project notes",
                "Итоги", "Summary",
                "Статистика", "Statistics",
                "Граф", "Graph",
                "Календарь", "Calendar",
                "СЕГОДНЯ", "TODAY",
                "В ЭТОТ ДЕНЬ", "ON THIS DAY",
                "В ЭТОТ ДЕНЬ (", "ON THIS DAY (",
                "В прошлые годы", "In previous years",
                "Период", "Period",
                "За всё время", "All time",
                "Год", "Year",
                "Месяц", "Month",
                "Сезон", "Season",
                "Зима", "Winter",
                "Весна", "Spring",
                "Лето", "Summer",
                "Осень", "Autumn",
                "РАЗНОЕ", "MISCELLANEOUS",
                "ПРОФИЛИ", "PROFILES",
                "МЕСТА", "PLACES",
                "ЧАСТЫЕ УПОМИНАНИЯ", "FREQUENT REFERENCES",
                "Подсчёт упоминаний дневника", "Counting diary references",
                "Подсчёт упоминаний…", "Counting references…",
                "Пока нет упоминаний", "No references yet",
                "Нет данных", "No data",
                "0 упоминаний", "0 references",
                "упоминаний", "references",
                "упоминаний за ", "references for ",
                "Нет записей", "No entries",
                "Запись пока пустая.", "This entry is empty.",
                "За сегодня записи ещё нет.", "There is no entry for today yet.",
                "За этот день записи ещё нет.", "There is no entry for this day yet.",
                "Пустая запись.", "Empty entry.",
                "Пока нет проектов и файлов.", "There are no projects or files yet.",
                "Пока нет файлов", "No files yet",
                "В этой папке пока нет файлов или подпапок.", "There are no files or subfolders in this folder yet.",
                "В этой папке пока нет заметок и подпапок.", "There are no notes or subfolders in this folder yet.",
                "Нет данных о словах", "No word data",
                "ДЕНЬ", "DAY",
                "НЕДЕЛЯ", "WEEK",
                "МЕСЯЦ", "MONTH",
                "ГОД", "YEAR",
                "РЕКОРДЫ", "RECORDS",
                "За сегодня", "Today",
                "За неделю", "This week",
                "За месяц", "This month",
                "За год", "This year",
                "записей", "entries",
                "слов", "words",
                "файлов", "files",
                "Шрифт", "Font",
                "Размер шрифта", "Font size",
                "Ширина редактора", "Editor width",
                "Ежедневная цель (слов)", "Daily goal (words)",
                "Плитки дневника", "Diary tiles",
                "Скрывать текст записи на стартовой странице", "Hide entry text on the home page",
                "Скрывать плитку календаря", "Hide calendar tile",
                "Скрывать плитку «Сегодня»", "Hide the Today tile",
                "Скрывать плитку «В этот день»", "Hide the On This Day tile",
                "Главный экран и навигация", "Home screen and navigation",
                "Открывать при запуске", "Open at startup",
                "Порядок списка разделов", "Section order",
                "Перемещайте разделы стрелками. Изменения сразу применяются к списку разделов.", "Move sections with the arrows. Changes are applied to the section list immediately.",
                "Показывать разделы", "Show sections",
                "Тема", "Theme",
                "Тема редактора", "Editor theme",
                "Тема применяется ко всему приложению. В светлых темах календарь и плитка «В этот день» получают более светлую поверхность.", "The theme applies throughout the app. In light themes, the Calendar and On This Day tiles use lighter surfaces.",
                "Стандартная", "Standard",
                "Абсолютно чёрная", "Pitch black",
                "Светлая", "Light",
                "Сепия", "Sepia",
                "Solarized — светлая", "Solarized light",
                "Solarized — чёрная", "Solarized black",
                "Solarized — красная", "Solarized red",
                "Solarized — серая", "Solarized gray",
                "Акцентный цвет", "Accent color",
                "Терракотовый (Yumant)", "Terracotta (Yumant)",
                "Жёлтый", "Yellow",
                "Зелёный", "Green",
                "Синий", "Blue",
                "Малиновый", "Crimson",
                "Коричневый", "Brown",
                "Красно-оранжевый", "Red-orange",
                "Розовый", "Pink",
                "Фиолетовый", "Purple",
                "Фиолетово-синий", "Violet blue",
                "Голубой", "Light blue",
                "Морская волна", "Sea green",
                "Травяной", "Grass green",
                "Изумрудный", "Emerald",
                "Светло-оранжевый", "Light orange",
                "Коралловый", "Coral",
                "Ярко-розовый", "Bright pink",
                "Сиреневый", "Lilac",
                "Небесно-голубой", "Sky blue",
                "Светло-голубой", "Pale blue",
                "Бирюзовый", "Turquoise",
                "Лаймовый", "Lime",
                "Золотой", "Gold",
                "Светло-розовый", "Light pink",
                "Тёмная бирюза", "Dark turquoise",
                "Янтарный", "Amber",
                "Тёмно-серый", "Dark gray",
                "Серый", "Gray",
                "Светло-серый", "Light gray",
                "Бордовый", "Burgundy",
                "Тёмно-красный", "Dark red",
                "Винный", "Wine red",
                "Красный", "Red",
                "Рубиновый", "Ruby",
                "Алый", "Scarlet",
                "Классический красный", "Classic red",
                "Кораллово-красный", "Coral red",
                "Светло-красный", "Light red",
                "Розово-красный", "Rose red",
                "Очень светлый красный", "Very light red",
                "Системный цвет Windows", "Windows system color",
                "приближённый", "approximate",
                "Markdown-разметка", "Markdown formatting",
                "Фокус на активном предложении", "Focus on the active sentence",
                "Резервное копирование WebDAV", "WebDAV backup",
                "Адрес WebDAV, например https://cloud.example/dav/", "WebDAV address, for example https://cloud.example/dav/",
                "Имя пользователя", "Username",
                "Пароль приложения", "App password",
                "Создавать копию автоматически при запуске", "Create a backup automatically at startup",
                "Папка на сервере", "Server folder",
                "Создать копию", "Create backup",
                "Создать резервную копию", "Create backup",
                "Показывать этапы и процент синхронизации", "Show synchronization stages and percentage",
                "Подготовка резервной копии WebDAV", "Preparing WebDAV backup",
                "Подсчёт локальных файлов", "Counting local files",
                "Создание папки резервной копии", "Creating backup folder",
                "Подготовка раздела", "Preparing section",
                "Создание папки", "Creating folder",
                "Передача файлов на WebDAV", "Uploading files to WebDAV",
                "Резервная копия завершена", "Backup completed",
                "Проверка резервной копии на сервере", "Checking backup on server",
                "Подготовка восстановления", "Preparing restore",
                "Восстановление файлов", "Restoring files",
                "Восстановление завершено", "Restore completed",
                "Подготовка восстановления WebDAV", "Preparing WebDAV restore",
                "Ошибка синхронизации", "Synchronization error",
                "Восстановление резервной копии…", "Restoring backup…",
                "Последняя копия: ещё не создавалась", "Last backup: not created yet",
                "Последняя копия: ", "Last backup: ",
                "Хранилище Yumant", "Yumant storage",
                "Не выбрано", "Not selected",
                "Не выбрана", "Not selected",
                "Папка подключена", "Folder connected",
                "Выбрать хранилище", "Choose storage folder",
                "Выбрать папку дневника", "Choose diary folder",
                "Файлы дневника", "Diary files",
                "Тип файла", "File type",
                "Тип проекта", "Project type",
                "Цель", "Goal",
                "Цель проекта", "Project goal",
                "Количество слов (0 — без цели)", "Word count (0 = no goal)",
                "Слов (0 — без цели)", "Words (0 = no goal)",
                "Название папки", "Folder name",
                "Название файла", "File name",
                "Название проекта", "Project name",
                "Название заметки", "Note name",
                "Название заметки без расширения", "Note name without extension",
                "Описание", "Description",
                "Описание и значок", "Description and icon",
                "Что хранится в этом проекте…", "What is stored in this project…",
                "Что хранится в этой папке заметок…", "What is stored in this notes folder…",
                "Значок", "Icon",
                "Например: роман, исследование, работа", "For example: novel, research, work",
                "Например: глава, черновик, персонаж", "For example: chapter, draft, character",
                "Файлы в корне проектов", "Files in project root",
                "Корень проектов", "Projects root",
                "Папка проекта", "Project folder",
                "Папка заметок", "Notes folder",
                "Текстовый файл", "Text file",
                "Текстовый файл (.txt)", "Text file (.txt)",
                "Документ Word (.docx)", "Word document (.docx)",
                "Документ Word", "Word document",
                "Текстовый документ из Yumant", "Yumant text document",
                "Режим чтения", "Reading mode",
                "Режим редактирования", "Editing mode",
                "Вернуться к редактированию", "Return to editing",
                "Чтение", "Read",
                "Структура документа", "Document outline",
                "Перейти в конец документа", "Go to end of document",
                "Заметки к файлу", "File notes",
                "План главы, идеи, задачи…", "Chapter outline, ideas, tasks…",
                "CTRL + → — открыть / закрыть", "CTRL + → — open / close",
                "Разбиение документа", "Document pagination",
                "По количеству слов", "By word count",
                "Экран", "Screen",
                "Книжная страница", "Book page",
                "Без страниц — сплошной текст", "No pages — continuous text",
                "Размер страницы (слов) — только для режима по количеству слов", "Page size (words) — only for word-count mode",
                "1000 слов", "1000 words",
                "Счётчик слов в редакторе", "Editor word counter",
                "Прогресс-бар цели файла", "File goal progress bar",
                "Показывать часы", "Show clock",
                "Горячие клавиши: Ctrl+Alt+Shift+W (счётчик), Ctrl+Alt+Shift+P (прогресс), Ctrl+Alt+Shift+C (часы).", "Shortcuts: Ctrl+Alt+Shift+W (counter), Ctrl+Alt+Shift+P (progress), Ctrl+Alt+Shift+C (clock).",
                "Режим печатной машинки (строка с курсором по центру)", "Typewriter mode (caret line centered)",
                "Скрыть панель", "Hide panel",
                "Скрыть панель команд", "Hide command bar",
                "Интервалы", "Spacing",
                "Убрать лишние интервалы", "Remove extra spacing",
                "Фокус", "Focus",
                "Фокус на предложении", "Sentence focus",
                "Новый", "New",
                "Документ", "Document",
                "Готово", "Done",
                "Открыт: ", "Opened: ",
                "Автосохранено: ", "Autosaved: ",
                "Черновик автоматически сохранён", "Draft saved automatically",
                "Открытие файла...", "Opening file...",
                "Открытие выбранного документа...", "Opening selected document...",
                "Документ не выбран", "No document selected",
                "Не удалось прочитать запись.", "Could not read the entry.",
                "Не удалось построить итоги: ", "Could not build the summary: ",
                "Не удалось подготовить хранилище: ", "Could not prepare storage: ",
                "Не удалось подключить папку дневника:\\n", "Could not connect the diary folder:\\n",
                "Не удалось подключить папку проектов:\\n", "Could not connect the projects folder:\\n",
                "Не удалось подключить папку заметок: ", "Could not connect the notes folder: ",
                "Не удалось открыть редактор:\\n", "Could not open the editor:\\n",
                "Не удалось открыть файл:\\n", "Could not open the file:\\n",
                "Не удалось сохранить файл:\\n", "Could not save the file:\\n",
                "Не удалось создать папку: ", "Could not create the folder: ",
                "Не удалось создать заметку: ", "Could not create the note: ",
                "Не удалось удалить папку: ", "Could not delete the folder: ",
                "Не удалось удалить файл: ", "Could not delete the file: ",
                "Не удалось переименовать папку: ", "Could not rename the folder: ",
                "Не удалось переименовать файл: ", "Could not rename the file: ",
                "Не удалось переименовать заметку: ", "Could not rename the note: ",
                "Не удалось открыть выбор папки: ", "Could not open the folder picker: ",
                "Не удалось создать хранилище: ", "Could not create storage: ",
                "Не удалось использовать эту папку как хранилище: ", "Could not use this folder as storage: ",
                "Не удалось обновить данные: ", "Could not refresh data: ",
                "Не удалось переключить страницу. Повторите переход.", "Could not switch pages. Please try again.",
                "Не удалось обновить отображение страницы.", "Could not refresh the page display.",
                "Не удалось открыть Yumant для поиска.", "Could not open Yumant for search.",
                "Название содержит недопустимые символы.", "The name contains invalid characters.",
                "Укажи допустимое имя папки.", "Enter a valid folder name.",
                "Укажи допустимое имя заметки.", "Enter a valid note name.",
                "Укажи допустимое имя файла.", "Enter a valid file name.",
                "Укажи допустимое название папки.", "Enter a valid folder name.",
                "Укажи цель от 1 до 1 000 000 слов в день.", "Enter a daily goal from 1 to 1,000,000 words.",
                "Введи целое неотрицательное число. 0 отключает цель.", "Enter a non-negative integer. 0 disables the goal.",
                "Введи целое положительное число или 0 для отключения цели.", "Enter a positive integer, or 0 to disable the goal.",
                "Введи название файла.", "Enter a file name.",
                "Введи название проекта.", "Enter a project name.",
                "Папка недоступна", "Folder unavailable",
                "Папка не выбрана.", "No folder selected.",
                "Хранилище не готово", "Storage is not ready",
                "Хранилище недоступно", "Storage unavailable",
                "Для работы приложения необходимо выбрать папку-хранилище. ", "A storage folder must be selected before using Yumant. ",
                "Выбор папки обязателен: без хранилища приложение не сможет сохранять ваши записи.", "Selecting a folder is required: without storage, the app cannot save your entries.",
                "Сначала выбери папки Дневника, Проектов и/или Заметок.", "First choose folders for Diary, Projects and/or Notes.",
                "Сначала выбери папку дневника в настройках редактора.", "First choose a diary folder in the editor settings.",
                "Сначала выбери папку дневника в параметрах редактора.", "First choose a diary folder in the editor settings.",
                "Сначала выбери папку, внутри которой будут храниться проекты.", "First choose the folder where projects will be stored.",
                "Связанный проект: ", "Linked project: ",
                "Резервная копия восстановлена: ", "Backup restored: ",
                "Ошибка WebDAV: ", "WebDAV error: ",
                "Ошибка восстановления: ", "Restore error: ",
                "Создание резервной копии…", "Creating backup…",
                "Файлы из последней копии будут восстановлены поверх одноимённых файлов. Остальные файлы не удаляются.", "Files from the latest backup will replace files with the same names. Other files will not be deleted.",
                "Восстановление WebDAV", "WebDAV restore",
                "На этом устройстве ещё нет сохранённого пути резервной копии. Сначала создай копию здесь.", "No backup location has been saved on this device yet. Create a backup here first.",
                "Не найдены локальные папки для восстановления.", "No local folders were found to restore.",
                "Окно выбора будет открыто снова.", "The selection dialog will open again.",
                "Поздравляем! Вы достигли ежедневной цели по проектам: ", "Congratulations! You reached your daily project goal: ",
                "Сегодня написано: ", "Written today: ",
                "Цель дня выполнена", "Daily goal completed",
                "Цель проекта достигнута", "Project goal reached",
                "Написано слов: ", "Words written: ",
                "Цель: ", "Goal: ",
                "Граф статичный", "Static graph",
                "Полный граф", "Full graph",
                "Подробный граф", "Detailed graph",
                "Состав графа", "Graph contents",
                "Размер узлов", "Node size",
                "Расстояние между узлами", "Distance between nodes",
                "Показать объекты без связей", "Show unlinked items",
                "Только созданные заметки", "Created notes only",
                "Граф: ", "Graph: ",
                "Граф: 0%", "Graph: 0%",
                "Пауза графа", "Pause graph",
                "Обновить граф", "Refresh graph",
                "Параметры графа", "Graph settings",
                "Предыдущий месяц", "Previous month",
                "Следующий месяц", "Next month",
                "Предыдущий день", "Previous day",
                "Следующий день", "Next day",
                "Предыдущий период", "Previous period",
                "Следующий период", "Next period",
                "Сегодня", "Today",
                "Пн", "Mo",
                "Вт", "Tu",
                "Ср", "We",
                "Чт", "Th",
                "Пт", "Fr",
                "Сб", "Sa",
                "Вс", "Su",
                "г. назад", "years ago",
                "в прошлые годы записей пока нет.", "there are no entries from previous years yet.",
                "Разместить настройки графа", "Graph settings",
                "Аналитика", "Analytics",
                "Архив", "Archive",
                "База данных", "Database",
                "Важное", "Important",
                "Газета", "Newspaper",
                "Головоломка", "Puzzle",
                "Горы", "Mountains",
                "Дом", "Home",
                "Заметка", "Note",
                "Запуск", "Launch",
                "Защита", "Security",
                "Игры", "Games",
                "Идеи", "Ideas",
                "Избранное", "Favorites",
                "Инструменты", "Tools",
                "Искусство", "Art",
                "Калькулятор", "Calculator",
                "Кино", "Movies",
                "Книга", "Book",
                "Код", "Code",
                "Контакт", "Contact",
                "Концепция", "Concept",
                "Кофе", "Coffee",
                "Кулинария", "Cooking",
                "Личное", "Personal",
                "Место", "Place",
                "Микроскоп", "Microscope",
                "Мир", "World",
                "Музыка", "Music",
                "Награда", "Award",
                "Ноутбук", "Laptop",
                "Облако", "Cloud",
                "Образование", "Education",
                "Общение", "Communication",
                "Папка", "Folder",
                "Письмо", "Mail",
                "Подарки", "Gifts",
                "Посылка", "Package",
                "Профиль", "Profile",
                "Путешествия", "Travel",
                "Работа", "Work",
                "Самолёт", "Airplane",
                "Список", "List",
                "Ссылка", "Link",
                "Финансы", "Finance",
                "Фото", "Photo",
                "Цели", "Goals",
                "Языки", "Languages",
                "Русский", "Russian",
                "Восстановить резервную копию", "Restore backup",
                "Поделиться документом", "Share document",
                "Заметки проекта", "Project notes",
                "Язык приложения", "App language",
                "Язык", "Language",
                "Sentence Focus включён", "Sentence Focus is on",
                "Sentence Focus выключен", "Sentence Focus is off",
                "Лишних пустых строк нет", "There are no extra blank lines",
                "Пустые строки нормализованы", "Blank lines normalized",
                "Восстановлен несохранённый черновик", "Unsaved draft restored",
                "Обнаружен несохранённый черновик.\\n\\nПоследний открытый документ: ", "An unsaved draft was found.\\n\\nLast opened document: ",
                "Восстановить черновик вместо него?", "Restore the draft instead?",
                "Оставить последний документ", "Keep the last document",
                "Документ изменился во время подготовки сохранения. Повторите сохранение.", "The document changed while preparing to save. Please save again.",
                "Не удалось открыть выбранный документ", "Could not open the selected document",
                "Не удалось открыть заметку проекта: ", "Could not open project note: ",
                "Не удалось создать DOCX: ", "Could not create DOCX: ",
                "Применяется только к области редактора.", "Applies only to the editor area.",
                "Обновить", "Refresh",
                "КАЛЕНДАРЬ", "CALENDAR",
                "Создать проект, папку или файл", "Create a project, folder or file",
                "Поиск проектов", "Search projects",
                "Создать заметку или папку", "Create a note or folder",
                "Поиск заметок", "Search notes",
                "ДНЕВНИК", "DIARY",
                "0 слов", "0 words",
                "ПРОЕКТЫ", "PROJECTS",
                "Дневник · общий рекорд", "Diary · all-time record",
                "Проекты · общий рекорд", "Projects · all-time record",
                "Заметки · общий рекорд", "Notes · all-time record",
                "Загрузка...", "Loading...",
                "Полгода", "Half-year",
                "Pantone 186 C (приближённый)", "Pantone 186 C (approximate)",
                "Pantone 485 C (приближённый)", "Pantone 485 C (approximate)",
                "Pantone 1797 C (приближённый)", "Pantone 1797 C (approximate)",
                "Pantone 200 C (приближённый)", "Pantone 200 C (approximate)",
                "Pantone 202 C (приближённый)", "Pantone 202 C (approximate)",
                "Pantone 293 C (приближённый)", "Pantone 293 C (approximate)",
                "Pantone 300 C (приближённый)", "Pantone 300 C (approximate)",
                "Pantone  process blue C (приближённый)", "Pantone process blue C (approximate)",
                "Pantone 347 C (приближённый)", "Pantone 347 C (approximate)",
                "Pantone 354 C (приближённый)", "Pantone 354 C (approximate)",
                "Pantone 021 C (приближённый)", "Pantone 021 C (approximate)",
                "Pantone 123 C (приближённый)", "Pantone 123 C (approximate)",
                "Pantone 2597 C (приближённый)", "Pantone 2597 C (approximate)",
                "Pantone 2725 C (приближённый)", "Pantone 2725 C (approximate)",
                "Pantone 2685 C (приближённый)", "Pantone 2685 C (approximate)",
                "Pantone 7461 C (приближённый)", "Pantone 7461 C (approximate)",
                "Pantone 3262 C (приближённый)", "Pantone 3262 C (approximate)",
                "Pantone 361 C (приближённый)", "Pantone 361 C (approximate)",
                "Pantone 375 C (приближённый)", "Pantone 375 C (approximate)",
                "Pantone 7408 C (приближённый)", "Pantone 7408 C (approximate)",
                "Pantone 7401 C (приближённый)", "Pantone 7401 C (approximate)",
                "Pantone 7527 C (приближённый)", "Pantone 7527 C (approximate)",
                "Структура", "Outline",
                "В режиме «Экран» размер страницы подстраивается под высоту и ширину редактора. «Книжная страница» рассчитана примерно на 300 слов. Перелистывание: PageUp / PageDown, точки справа или горизонтальный свайп в режимах «Экран» и «Книжная страница». Вертикальная прокрутка страницу не перелистывает. Предложения не разрываются.", "In Screen mode, the page size adapts to the editor's height and width. Book Page mode is designed for about 300 words. Turn pages with PageUp / PageDown, the dots on the right, or a horizontal swipe in Screen and Book Page modes. Vertical scrolling does not turn pages. Sentences are never split.",
                "МОЙ НОВЫЙ ПРОЕКТ", "MY NEW PROJECT",
                "Папка хранения ещё не выбрана. При создании первой заметки программа предложит выбрать основное расположение.", "The storage folder has not been selected yet. When you create the first note, the app will ask you to choose its main location.",
                "Папка-хранилище ещё не выбрана. Чтобы пользоваться Yumant, необходимо выбрать папку. ", "A storage folder has not been selected. You must choose one to use Yumant. ",
                "Выберите отдельную папку для хранилища, а не одну из уже подключённых папок дневника, проектов или заметок. Старые данные будут скопированы автоматически.", "Choose a separate storage folder, not one of the already connected Diary, Projects or Notes folders. Existing data will be copied automatically.",
                "Выбранная папка находится внутри одной из старых папок. Выберите отдельную папку-хранилище вне старых каталогов, чтобы миграция прошла без вложенного копирования.", "The selected folder is inside one of the old folders. Choose a separate storage folder outside the old directories to avoid nested copying during migration.",
                "Выберите отдельную папку для хранилища", "Choose a separate storage folder",
                "Откройте список разделов", "Open the section list",
                "Добавить", "Add",
                "Включено", "Enabled",
                "Выключено", "Disabled",
                "Найдено", "Found",
                "Скрыть", "Hide",
                "Показать", "Show",
                "Поиск", "Search",
                "Пусто", "Empty",
                "Обновить данные", "Refresh data",
                "Обновить данные дневника", "Refresh diary data",
                "График", "Chart",
                "Записей", "Entries",
                "Слов", "Words",
                "Нет записи с подсчитанными словами", "No entry with a word count",
                "Нет записей о написанных словах за год", "No recorded word totals for this year",
                "Пока нет годовой статистики дневника.", "There is no yearly diary statistics yet.",
                "Полный граф отключён на Surface RT / Surface 2 и слабых устройствах. Если модель процессора не удаётся надёжно определить, используйте режим Дневник или Подробный граф.", "The Full Graph is disabled on Surface RT / Surface 2 and low-powered devices. If the processor model cannot be identified reliably, use Diary or Detailed Graph mode.",
                "Полный граф недоступен на Surface RT, Surface 2 и устройствах с процессорами ниже Intel Core i3. Выберите режим Дневник или Подробный граф.", "The Full Graph is unavailable on Surface RT, Surface 2 and devices with processors below Intel Core i3. Choose Diary or Detailed Graph mode.",
                " полугодие ", " half-year ",
                "Показать годовую статистику дневника", "Show yearly diary statistics",
                "В этот день", "On this day",
                "Не удалось открыть редактор: ", "Could not open the editor: ",
                "Не удалось открыть файл: ", "Could not open the file: ",
                "Не удалось сохранить файл: ", "Could not save the file: ",
                "Не удалось подключить папку дневника: ", "Could not connect the diary folder: ",
                "Не удалось подключить папку проектов: ", "Could not connect the projects folder: ",
                "Не удалось создать файл. Возможно, имя уже занято.  ", "Could not create the file. The name may already be in use.  ",
                "Не удалось создать проект.  Возможно, проект с таким названием уже существует.  ", "Could not create the project. A project with this name may already exist.  ",
                "Не удалось открыть файл", "Could not open the file",
                "строк", "lines",
                " строк", " lines",
                " слов", " words",
                " файлов", " files",
                " записей", " entries",
                "файл и проект не записаны", "file and project are not recorded",
                "файл и проект не записаны в старых данных", "file and project are not recorded in older data",
                "А Юмант — имя первой собаки автора.", "And Yumant is the name of the author's first dog.",
                "Исходный код опубликован открыто.", "The source code is publicly available.",
                "Возможности", "Features",
                "СОЧЕТАНИЯ КЛАВИШ", "KEYBOARD SHORTCUTS",
                "Об авторе", "About the author",
                "Заметки «", "Notes “",
                "» ещё нет. Выбери папку назначения:", "” do not exist yet. Choose a destination folder:",
                "Название заметки содержит недопустимые символы.", "The note name contains invalid characters.",
                "Нельзя", "Not allowed",
                "Удалить папку «", "Delete folder “",
                "» вместе со всеми вложенными файлами и папками?", "” and all its nested files and folders?",
                "» вместе со всем содержимым?", "” and all its contents?",
                "Наука", "Science",
                "Наушники", "Headphones",
                "Цель файла «", "Goal for file “",
                "Удалить файл «", "Delete file “",
                "»?", "”?",
                "Проект «", "Project “",
                "Поздравляем!  Проект «", "Congratulations! Project “",
                "» достиг цели!  ", "” reached its goal!  ",
                " Цель: ", " Goal: ",
                "Проект", "Project",
                "Добро пожаловать в Yumant!  ", "Welcome to Yumant!  ",
                "В ней Yumant создаст папки «Дневник», «Проекты» и «Заметки».  ", "Yumant will create the “Diary”, “Projects” and “Notes” folders there.  ",
                " Повторите выбор хранилища.", " Please choose the storage folder again.",
                " Выберите другую папку.", " Choose another folder.",
                "За ", "For ",
                " слов  ·  ", " words · ",
                "Укажи адрес WebDAV.", "Enter a WebDAV address.",
                " слов!  ", " words!  ",
                "» из «", "” of “",
                "Дневник · ", "Diary · ",
                " слов · самая большая запись", " words · largest entry",
                "Проекты · ", "Projects · ",
                "Сначала выберите основную папку в разделе «Заметки». Проектные заметки будут храниться в подпапке «Заметки из проектов».", "First select the main folder in the Notes section. Project notes will be stored in the “Project Notes” subfolder.",
                "Обнаружен несохранённый черновик.\n\nПоследний открытый документ: ", "An unsaved draft was found.\n\nLast opened document: ",
                "Не удалось открыть выбранный документ: ", "Could not open the selected document: ",
                "Заметка из Yumant", "Yumant note",
                "Редактировать", "Edit",
                "Пользовательский цвет (", "Custom color (",
                "Показывать годовую статистику дневника", "Show yearly diary statistics",
                "Поздравляем!", "Congratulations!",
                "» достиг цели!", "” reached the goal!",
                "Цель ", "Goal ",
                "слов!", "words!",
                "слов.", "words.",
                "Введи цвет в формате #RRGGBB.", "Enter a color in #RRGGBB format.",
            };

            for (int i = 0; i + 1 < pairs.Length; i += 2)
                map[pairs[i]] = pairs[i + 1];
            return map;
        }

        private static Dictionary<string, string> CreateReverseDictionary()
        {
            Dictionary<string, string> reverse = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> pair in RussianToEnglish)
                if (!reverse.ContainsKey(pair.Value)) reverse.Add(pair.Value, pair.Key);
            return reverse;
        }
    }
}
