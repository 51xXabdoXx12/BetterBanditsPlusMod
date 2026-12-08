using TaleWorlds.Localization;

namespace BetterBandits
{
    // يحوّل النص إلى مفتاح قابل للترجمة. النص الثاني احتياطي إن لم يوجد المفتاح.
    public static class BBText
    {
        public static TextObject T(string id, string fallback)
        {
            return new TextObject("{=" + id + "}" + fallback);
        }

        public static TextObject T(string id, string fallback, params (string key, string value)[] vars)
        {
            TextObject t = T(id, fallback);
            foreach (var v in vars) t.SetTextVariable(v.key, v.value);
            return t;
        }

        // نص عادي (string) للأماكن التي تقبل string فقط، مثل InformationMessage
        public static string S(string id, string fallback, params (string key, string value)[] vars)
        {
            return T(id, fallback, vars).ToString();
        }
        public static string Difficulty(BanditDifficulty d)
        {
            switch (d)
            {
                case BanditDifficulty.Easy: return S("bb_diff_easy", "Easy");
                case BanditDifficulty.Medium: return S("bb_diff_medium", "Medium");
                case BanditDifficulty.Hard: return S("bb_diff_hard", "Hard");
                default: return S("bb_diff_default", "Default");
            }
        }
    }
}