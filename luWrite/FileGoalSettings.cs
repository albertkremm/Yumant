using System;
using Windows.Storage;

namespace Yumant
{
    // Цели по отдельным файлам (слов). Общий код для главной страницы
    // (карточки файлов проекта) и редактора (счётчик «слов / цель»).
    // Значения лежат в LocalSettings по ключу Yumant_FileGoal_<путь>.
    internal static class FileGoalSettings
    {
        private const string KeyPrefix = "Yumant_FileGoal_";

        public static string GetKey(StorageFile file)
        {
            if (file == null) return "";
            string path = file.Path;
            if (String.IsNullOrEmpty(path)) return "";

            string sanitized = path.Replace("\\", "_").Replace("/", "_").Replace(":", "_");

            // LocalSettings ограничивает длину ключа 255 символами.
            // Для очень длинных путей используем стабильный хеш + хвост пути.
            if (sanitized.Length > 200)
            {
                ulong hash = 14695981039346656037UL;
                foreach (char c in path) { hash ^= c; hash *= 1099511628211UL; }
                sanitized = "H" + hash.ToString("X16") + "_" + sanitized.Substring(sanitized.Length - 100);
            }
            return sanitized;
        }

        public static int Get(StorageFile file)
        {
            string key = GetKey(file);
            if (String.IsNullOrEmpty(key)) return 0;

            try
            {
                object value = ApplicationData.Current.LocalSettings.Values[KeyPrefix + key];
                int goal;
                if (value != null && Int32.TryParse(value.ToString(), out goal) && goal > 0) return goal;
            }
            catch { }
            return 0;
        }

        public static void Set(StorageFile file, int goal)
        {
            string key = GetKey(file);
            if (String.IsNullOrEmpty(key)) return;

            try { ApplicationData.Current.LocalSettings.Values[KeyPrefix + key] = goal; }
            catch { }
        }
    }
}
