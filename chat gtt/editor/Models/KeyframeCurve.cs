using System;
using System.Collections.Generic;
using System.Globalization;

namespace SoloEditor.Models
{
    public class PropertyKey
    {
        public double Time { get; set; }
        public double Value { get; set; }
    }

    public static class KeyframeCurve
    {
        public static bool Has(Dictionary<string, List<PropertyKey>> curves, string name)
        {
            return curves != null && curves.ContainsKey(name) && curves[name].Count != 0;
        }

        public static void Set(Dictionary<string, List<PropertyKey>> curves, string name, double time, double value, bool toggle)
        {
            List<PropertyKey> keys;
            if (!curves.TryGetValue(name, out keys)) curves.Add(name, keys = new List<PropertyKey>());
            var existing = keys.Find(k => Math.Abs(k.Time - time) < 0.0001);
            if (existing != null && toggle) keys.Remove(existing);
            else if (existing != null) existing.Value = value;
            else keys.Add(new PropertyKey { Time = time, Value = value });
            keys.Sort((a, b) => a.Time.CompareTo(b.Time));
            if (keys.Count == 0) curves.Remove(name);
        }

        public static double At(Dictionary<string, List<PropertyKey>> curves, string name, double time, double fallback, bool hold = false)
        {
            if (!Has(curves, name)) return fallback;
            var keys = curves[name];
            if (time <= keys[0].Time) return keys[0].Value;
            for (int i = 1; i < keys.Count; i++)
            {
                var a = keys[i - 1];
                var b = keys[i];
                if (time < b.Time)
                    return hold ? a.Value : a.Value + (b.Value - a.Value) * (time - a.Time) / (b.Time - a.Time);
            }
            return keys[keys.Count - 1].Value;
        }

        public static string Expression(Dictionary<string, List<PropertyKey>> curves, string name, string time,
            double fallback, bool hold = false)
        {
            if (!Has(curves, name)) return N(fallback);
            var keys = curves[name];
            string result = N(keys[keys.Count - 1].Value);
            for (int i = keys.Count - 2; i >= 0; i--)
            {
                var a = keys[i];
                var b = keys[i + 1];
                string value = hold ? N(a.Value) : N(a.Value) + "+(" + N(b.Value - a.Value) + ")*clip((" +
                    time + "-" + N(a.Time) + ")/" + N(b.Time - a.Time) + ",0,1)";
                result = "if(lt(" + time + "," + N(b.Time) + ")," + value + "," + result + ")";
            }
            return result;
        }

        private static string N(double value)
        {
            return "(" + value.ToString("0.########", CultureInfo.InvariantCulture) + ")";
        }
    }
}
