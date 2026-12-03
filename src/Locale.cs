using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;

namespace LabMon
{
    static class Locale
    {
        static readonly Dictionary<string, string[]> messages = new Dictionary<string, string[]>();
        public static readonly string[] Codes;
        static int index;
        static ResourceDictionary resources;
        public static CultureInfo Culture { get; private set; }
        public static string Code => Codes[index];

        static Locale()
        {
            using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("Strata.Strings")))
            {
                Codes = reader.ReadLine().Split('\t').Skip(1).ToArray();
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    var fields = line.Split('\t');
                    messages.Add(fields[0], fields.Skip(1).ToArray());
                }
            }
            SetCulture(Resolve(CultureInfo.CurrentUICulture.Name));
        }

        public static string Preference(string value) =>
            Codes.FirstOrDefault(code => string.Equals(code, value, StringComparison.OrdinalIgnoreCase)) ?? "system";

        public static string Resolve(string tag)
        {
            var parts = (tag ?? "").ToLowerInvariant().Split('-');
            if (parts[0] == "zh")
                return parts.Contains("hant") || (!parts.Contains("hans") && parts.Any(p => p == "tw" || p == "hk" || p == "mo")) ? "zh-TW" : "zh-CN";
            return Codes.FirstOrDefault(code => code.Split('-')[0] == parts[0]) ?? "en";
        }

        static void SetCulture(string code)
        {
            index = Array.IndexOf(Codes, code);
            Culture = CultureInfo.CreateSpecificCulture(code);
        }

        public static void Select(string preference)
        {
            string code = Preference(preference);
            if (code == "system") code = Resolve(CultureInfo.CurrentUICulture.Name);
            if (resources != null && code == Code) return;
            SetCulture(code);
            var next = new ResourceDictionary();
            foreach (var pair in messages) next.Add("i18n." + pair.Key, pair.Value[index]);
            var dictionaries = Application.Current.Resources.MergedDictionaries;
            if (resources != null && dictionaries.Contains(resources)) dictionaries[dictionaries.IndexOf(resources)] = next;
            else dictionaries.Add(next);
            resources = next;
        }

        public static string NativeName(string code) => messages["nativeName"][Array.IndexOf(Codes, code)];
        public static string T(string key) => messages[key][index];
        public static string T(string key, params object[] values) => string.Format(Culture, T(key), values);
        public static void Bind(FrameworkElement element, DependencyProperty property, string key) =>
            element.SetResourceReference(property, "i18n." + key);

        public static TException Fault<TException>(string key, Func<string, TException> create, params object[] values) where TException : Exception
        {
            var error = create(T(key, values));
            error.Data["Strata.Message"] = key;
            error.Data["Strata.Values"] = values;
            return error;
        }
        public static string Describe(Exception error) => error.Data["Strata.Message"] is string key ? T(key, (object[])error.Data["Strata.Values"]) : error.Message;
    }
}
