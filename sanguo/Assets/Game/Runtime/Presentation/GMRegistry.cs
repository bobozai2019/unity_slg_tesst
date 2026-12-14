#if UNITY_EDITOR || SANGUO_GM
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Sanguo.Presentation
{
    [Serializable] public class GMOption
    {
        public string label, value;
    }

    [Serializable] public class GMItem
    {
        public string id, name, group, kind, type, valueType, defaultValue, min, max, step, scope, applyMode, description;
        public GMOption[] options;
        public int sort;
        public bool confirm, enabled;
        [NonSerialized] public string key, module, moduleName, error;
    }

    [Serializable] public class GMModule
    {
        public string id, name;
        public int sort;
        public GMItem[] items;
    }

    [Serializable] public class GMConfig
    {
        public int schemaVersion;
        public GMModule[] modules;

        public static List<GMItem> Parse(string json)
        {
            var table = JsonUtility.FromJson<GMConfig>(json);
            if (table?.schemaVersion != 1 || table.modules == null) throw new FormatException("GM 表版本或结构无效");
            var rows = new List<GMItem>();
            var groups = table.modules.Where(m => m != null).OrderBy(m => m.sort).ToList();
            foreach (var m in groups)
            {
                foreach (var i in (m.items ?? Array.Empty<GMItem>()).Where(i => i != null).OrderBy(i => i.sort))
                {
                    i.module = m.id;
                    i.moduleName = m.name;
                    i.key = m.id + "." + i.id;
                    try
                    {
                        if (string.IsNullOrWhiteSpace(m.id) || string.IsNullOrWhiteSpace(i.id) ||
                            m.id.Contains(".") || i.id.Contains(".") || groups.Count(x => x.id == m.id) > 1 ||
                            string.IsNullOrWhiteSpace(i.name) || string.IsNullOrWhiteSpace(m.name))
                            throw new FormatException("名称或标识错误");
                        GMRegistry.Validate(i);
                    }
                    catch (Exception e) { i.error = e.Message; }
                    if (rows.Any(x => x.key == i.key))
                    {
                        i.error = "重复标识 " + i.key;
                        rows.First(x => x.key == i.key).error = i.error;
                        continue;
                    }
                    rows.Add(i);
                }
            }
            return rows.Where(i => i.enabled).ToList();
        }
    }

    public sealed class GMRegistry : IDisposable
    {
        internal sealed class Binding
        {
            public string kind, valueType;
            public bool staged;
            public Func<string> get, check;
            public Action<object> set;
            public GMRegistry owner;
        }

        private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
        private readonly string prefix;
        internal readonly Dictionary<string, Binding> bindings = new();
        internal Action<Dictionary<string, object>> commit;
        internal Action<string> stagedChanged;
        internal bool disposed;
        public GMRegistry(string module) => prefix = module + ".";
        public void Dispose()
        {
            disposed = true;
            bindings.Clear();
            commit = null;
        }

        public void Batch(Action<Dictionary<string, object>> handler) => commit = handler;

        public void Setting<T>(string id, Func<T> get, Action<T> set, Func<string> check = null) =>
            Add(id, "Setting", typeof(T), () => Format(get()), v => set((T)v), check);

        public void Staged<T>(string id, Func<string> display, Func<string> check = null) =>
            Add(id, "Setting", typeof(T), display, null, check, true);

        public void Command<T>(string id, Action<T> run, Func<string> check = null) =>
            Add(id, "Command", typeof(T), null, v => run((T)v), check);

        public void Command(string id, Action run, Func<string> check = null) =>
            Add(id, "Command", typeof(void), null, _ => run(), check);

        public void ReadOnly<T>(string id, Func<T> get, Func<string> check = null) =>
            Add(id, "ReadOnly", typeof(T), () => Format(get()), null, check);

        private void Add(string id, string kind, Type type, Func<string> get, Action<object> set,
            Func<string> check, bool staged = false)
        {
            if (disposed) throw new ObjectDisposedException(prefix);
            if (string.IsNullOrWhiteSpace(id) || id.Contains(".")) throw new ArgumentException("无效调试项标识");
            var binding = new Binding
            {
                owner = this, kind = kind, get = get, set = set, check = check, staged = staged,
                valueType = type == typeof(int) ? "Int" : type == typeof(bool) ? "Bool" :
                    type == typeof(float) ? "Float" : type == typeof(Vector2) ? "Vector2" :
                    type == typeof(string) ? "String" : type == typeof(void) ? "None" : "Unsupported"
            };
            if (!bindings.TryAdd(prefix + id, binding)) bindings[prefix + id] = null;
        }

        internal static string Format(object v) => v is bool b ? (b ? "true" : "false") :
            v is Vector2 xy ? FormattableString.Invariant($"{xy.x},{xy.y}") : Convert.ToString(v, Culture);

        internal static void Validate(GMItem i)
        {
            bool valid = i.kind switch
            {
                "ReadOnly" => i.type == "Label" && i.applyMode == "None",
                "Setting" => i.type != "Label" && i.type != "Button" &&
                    (i.applyMode == "Immediate" || i.applyMode == "Submit" || i.applyMode == "Restart"),
                "Command" => i.type != "Label" && i.applyMode == "Submit",
                _ => false
            };
            valid &= i.type switch
            {
                "Button" => i.valueType == "None",
                "Number" or "Slider" => i.valueType == "Int" || i.valueType == "Float",
                "Input" => i.valueType == "String",
                "Dropdown" => i.options?.Length > 0,
                "Toggle" => i.valueType == "Bool",
                "Vector2" => i.valueType == "Vector2",
                "Label" => true,
                _ => false
            };
            if (!valid || !(i.scope is "Global" or "World" or "City" or "LocalBattle"))
                throw new FormatException("控件或作用域不匹配");
            if (!(i.valueType is "Bool" or "Int" or "Float" or "Vector2" or "String" or "None") ||
                (i.valueType == "None" && i.type != "Button")) throw new FormatException("数据类型无效");
            if (i.type == "Dropdown")
            {
                var seen = new HashSet<string>();
                foreach (var o in i.options)
                    if (string.IsNullOrEmpty(o.label) || !seen.Add(Format(ConvertInput(i, o.value))))
                        throw new FormatException("选项错误");
            }
            if (!string.IsNullOrEmpty(i.defaultValue)) ConvertInput(i, i.defaultValue);
            if (i.valueType is "Int" or "Float")
            {
                double Bound(string s) => i.valueType == "Int" ? (double)Integer(s) : Number(s);
                if (i.type == "Slider" && !(Bound(i.min) < Bound(i.max))) throw new FormatException("滑动范围错误");
                if (i.type == "Slider")
                {
                    var range = DecimalInput(i.max) - DecimalInput(i.min);
                    var increment = string.IsNullOrEmpty(i.step) ? (i.valueType == "Int" ? 1m : .01m) : DecimalInput(i.step);
                    if (increment <= 0 || range / increment > int.MaxValue) throw new FormatException("滑条步长无效");
                }
                if (!string.IsNullOrEmpty(i.step) && Bound(i.step) <= 0) throw new FormatException("步长错误");
                var low = string.IsNullOrEmpty(i.min) ? double.NegativeInfinity : Bound(i.min);
                var high = string.IsNullOrEmpty(i.max) ? double.PositiveInfinity : Bound(i.max);
                if (low > high) throw new FormatException("范围错误");
            }
        }

        private static int Integer(string raw) =>
            int.TryParse(raw, NumberStyles.Integer, Culture, out var n) ? n : throw new FormatException("请输入整数");

        internal static decimal DecimalInput(string raw) =>
            decimal.TryParse(raw, NumberStyles.Float, Culture, out var n) ? n : throw new FormatException("数值精度超出范围");

        private static float Number(string raw)
        {
            if (!float.TryParse(raw, NumberStyles.Float, Culture, out var f) || !float.IsFinite(f))
                throw new FormatException("请输入有效数字");
            return f;
        }

        public static object ConvertInput(GMItem i, string raw)
        {
            if (i.type == "Dropdown" && !i.options.Any(o => o?.value == raw)) throw new FormatException("选项无效");
            if (i.valueType == "Vector2")
            {
                var p = (raw ?? "").Split(',');
                if (p.Length != 2) throw new FormatException("请输入 X 和 Z");
                return new Vector2(Number(p[0]), Number(p[1]));
            }
            if (i.valueType == "None") return null;
            if (i.valueType == "String") return raw ?? "";
            if (i.valueType == "Bool" && bool.TryParse(raw, out var b)) return b;
            if (i.valueType == "Int")
            {
                int n = Integer(raw);
                int origin = string.IsNullOrEmpty(i.min) ? 0 : Integer(i.min);
                if ((!string.IsNullOrEmpty(i.min) && n < origin) || (!string.IsNullOrEmpty(i.max) && n > Integer(i.max)))
                    throw new FormatException("数值超出范围");
                if (!string.IsNullOrEmpty(i.step) && (Integer(i.step) <= 0 || ((long)n - origin) % Integer(i.step) != 0))
                    throw new FormatException("步长应为 " + i.step);
                return n;
            }
            if (i.valueType == "Float")
            {
                var n = Number(raw);
                if ((!string.IsNullOrEmpty(i.min) && n < Number(i.min)) ||
                    (!string.IsNullOrEmpty(i.max) && n > Number(i.max))) throw new FormatException("数值超出范围");
                if (!string.IsNullOrEmpty(i.step))
                {
                    decimal step = DecimalInput(i.step);
                    decimal origin = string.IsNullOrEmpty(i.min) ? 0 : DecimalInput(i.min);
                    if (step <= 0 || (DecimalInput(raw) - origin) % step != 0)
                        throw new FormatException("步长应为 " + i.step);
                }
                return n;
            }
            throw new FormatException("参数类型错误");
        }
    }
}
#endif
