namespace Yumant
{
    internal static class AboutContent
    {
        public static string Title
        {
            get { return YumantLocalization.IsEnglish ? "About Yumant" : "О Yumant"; }
        }

        public static string Text
        {
            get
            {
                if (YumantLocalization.IsEnglish)
                {
                    return @"Yumant is independent alternative to Obsidian, iA Writer and Ulysses for Windows 8.1 and Windows 8.1 RT.";
                }

                return @"Yumant —  самостоятельная альтернатива Obsidian, iA Writer и Ulysses для Windows 8.1 и Windows 8.1 RT. Потом че-нибудь напишу сюда красивое.";
            }
        }
    }
}