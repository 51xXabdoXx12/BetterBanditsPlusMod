using TaleWorlds.Localization;

namespace BetterBandits
{
    internal static class Loc
    {
        // id = معرّف النص بملف الـ XML ، en = النص الإنجليزي الاحتياطي
        public static string T(string id, string en)
        {
            return new TextObject("{=" + id + "}" + en).ToString();
        }

        public static string T(string id, string en, string varName, string varValue)
        {
            var t = new TextObject("{=" + id + "}" + en);
            t.SetTextVariable(varName, varValue);
            return t.ToString();
        }
    }
}