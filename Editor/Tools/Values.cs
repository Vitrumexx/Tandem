#pragma warning disable 0618
using System;
using System.Globalization;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Tandem
{
    internal static class Values
    {
        public static string F(float value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        public static string V(Vector3 v)
        {
            return "(" + F(v.x) + ", " + F(v.y) + ", " + F(v.z) + ")";
        }

        public static bool TryFloats(JToken token, out float[] values)
        {
            values = null;
            if (token == null) return false;
            var array = token as JArray;
            if (array != null)
            {
                values = new float[array.Count];
                for (int i = 0; i < array.Count; i++)
                {
                    if (!TryFloat(array[i], out values[i])) return false;
                }
                return true;
            }
            var obj = token as JObject;
            if (obj != null)
            {
                string[] keys = { "x", "y", "z", "w" };
                var list = new System.Collections.Generic.List<float>();
                foreach (string key in keys)
                {
                    float f;
                    if (obj[key] == null) break;
                    if (!TryFloat(obj[key], out f)) return false;
                    list.Add(f);
                }
                values = list.ToArray();
                return values.Length > 0;
            }
            if (token.Type == JTokenType.String)
            {
                string[] parts = token.ToString().Trim('(', ')', '[', ']', ' ').Split(',');
                values = new float[parts.Length];
                for (int i = 0; i < parts.Length; i++)
                {
                    if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out values[i])) return false;
                }
                return true;
            }
            return false;
        }

        static bool TryFloat(JToken token, out float value)
        {
            value = 0;
            if (token == null) return false;
            if (token.Type == JTokenType.Integer || token.Type == JTokenType.Float)
            {
                value = (float)token.Value<double>();
                return true;
            }
            return float.TryParse(token.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        public static bool TryVector3(JToken token, out Vector3 v)
        {
            v = Vector3.zero;
            float[] f;
            if (!TryFloats(token, out f) || f.Length != 3) return false;
            v = new Vector3(f[0], f[1], f[2]);
            return true;
        }

        public static bool TryColor(JToken token, out Color color)
        {
            color = Color.white;
            if (token == null) return false;
            if (token.Type == JTokenType.String)
            {
                string s = token.ToString().Trim();
                if (ColorUtility.TryParseHtmlString(s, out color)) return true;
                if (!s.StartsWith("#", StringComparison.Ordinal) && ColorUtility.TryParseHtmlString("#" + s, out color)) return true;
            }
            float[] f;
            if (!TryFloats(token, out f) || f.Length < 3) return false;
            bool bytes = f[0] > 1.001f || f[1] > 1.001f || f[2] > 1.001f;
            float k = bytes ? 1f / 255f : 1f;
            float a = f.Length > 3 ? (bytes && f[3] > 1.001f ? f[3] / 255f : f[3]) : 1f;
            color = new Color(f[0] * k, f[1] * k, f[2] * k, a);
            return true;
        }

        static Type ExpectedType(SerializedProperty p)
        {
            string type = p.type;
            int start = type.IndexOf("PPtr<", StringComparison.Ordinal);
            if (start < 0) return null;
            string name = type.Substring(start + 5).TrimEnd('>').TrimStart('$');
            if (name == "GameObject") return typeof(GameObject);
            Type component = TypeResolver.Component(name);
            if (component != null) return component;
            foreach (Type t in TypeCache.GetTypesDerivedFrom<UnityEngine.Object>())
            {
                if (t.Name == name) return t;
            }
            return null;
        }

        static UnityEngine.Object Coerce(UnityEngine.Object obj, Type expected, string componentName)
        {
            if (obj == null) return null;
            var go = obj as GameObject;
            var comp = obj as Component;
            if (!string.IsNullOrEmpty(componentName))
            {
                Type t = TypeResolver.Component(componentName);
                GameObject host = go != null ? go : (comp != null ? comp.gameObject : null);
                if (t != null && host != null) return host.GetComponent(t);
            }
            if (expected == null) return obj;
            if (expected.IsInstanceOfType(obj)) return obj;
            if (expected == typeof(GameObject) && comp != null) return comp.gameObject;
            if (typeof(Component).IsAssignableFrom(expected))
            {
                GameObject host = go != null ? go : (comp != null ? comp.gameObject : null);
                if (host != null) return host.GetComponent(expected);
            }
            return obj;
        }

        static bool TryObject(SerializedProperty p, JToken token, out UnityEngine.Object result, out string error)
        {
            result = null;
            error = null;
            if (token == null || token.Type == JTokenType.Null) return true;
            Type expected = ExpectedType(p);
            string componentName = null;
            JToken idToken = null;
            string assetPath = null;
            string scenePath = null;

            var obj = token as JObject;
            if (obj != null)
            {
                idToken = obj["id"];
                assetPath = obj.Value<string>("asset");
                scenePath = obj.Value<string>("path");
                componentName = obj.Value<string>("component");
            }
            else if (token.Type == JTokenType.Integer)
            {
                idToken = token;
            }
            else
            {
                string s = token.ToString();
                if (s.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) || s.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase)) assetPath = s;
                else scenePath = s;
            }

            if (assetPath != null)
            {
                Type loadType = expected != null && !typeof(Component).IsAssignableFrom(expected) ? expected : typeof(UnityEngine.Object);
                UnityEngine.Object asset = AssetDatabase.LoadAssetAtPath(assetPath, loadType);
                if (asset == null) asset = AssetDatabase.LoadMainAssetAtPath(assetPath);
                if (asset == null)
                {
                    error = "asset not found: " + assetPath;
                    return false;
                }
                result = Coerce(asset, expected, componentName);
                return true;
            }

            UnityEngine.Object found = null;
            if (idToken != null)
            {
                found = EditorUtility.InstanceIDToObject(idToken.Value<int>());
                if (found == null)
                {
                    error = "no object with id " + idToken;
                    return false;
                }
            }
            else if (scenePath != null)
            {
                found = SceneQuery.TryResolve(scenePath);
                if (found == null)
                {
                    error = "object not found: " + scenePath;
                    return false;
                }
            }
            result = Coerce(found, expected, componentName);
            if (result == null)
            {
                error = "the referenced object has no component of the expected type" + (expected != null ? " " + expected.Name : "");
                return false;
            }
            return true;
        }

        public static string Write(SerializedProperty p, JToken value)
        {
            float[] f;
            switch (p.propertyType)
            {
                case SerializedPropertyType.Integer:
                case SerializedPropertyType.ArraySize:
                case SerializedPropertyType.Character:
                {
                    long n;
                    if (value.Type == JTokenType.Integer || value.Type == JTokenType.Float) n = (long)value.Value<double>();
                    else if (value.Type == JTokenType.Boolean) n = value.Value<bool>() ? 1 : 0;
                    else if (!long.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return "expected an integer";
                    p.longValue = n;
                    return null;
                }
                case SerializedPropertyType.Boolean:
                {
                    if (value.Type == JTokenType.Boolean) p.boolValue = value.Value<bool>();
                    else
                    {
                        string s = value.ToString().ToLowerInvariant();
                        if (s == "true" || s == "1") p.boolValue = true;
                        else if (s == "false" || s == "0") p.boolValue = false;
                        else return "expected true or false";
                    }
                    return null;
                }
                case SerializedPropertyType.Float:
                {
                    double d;
                    if (value.Type == JTokenType.Integer || value.Type == JTokenType.Float) d = value.Value<double>();
                    else if (!double.TryParse(value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return "expected a number";
                    p.doubleValue = d;
                    return null;
                }
                case SerializedPropertyType.String:
                    p.stringValue = value.Type == JTokenType.Null ? "" : value.ToString();
                    return null;
                case SerializedPropertyType.Color:
                {
                    Color c;
                    if (!TryColor(value, out c)) return "expected a color such as \"#FF8800\" or [1, 0.5, 0, 1]";
                    p.colorValue = c;
                    return null;
                }
                case SerializedPropertyType.ObjectReference:
                {
                    UnityEngine.Object obj;
                    string error;
                    if (!TryObject(p, value, out obj, out error)) return error;
                    p.objectReferenceValue = obj;
                    if (obj != null && p.objectReferenceValue == null) return "the object is not compatible with this field";
                    return null;
                }
                case SerializedPropertyType.LayerMask:
                {
                    if (value.Type == JTokenType.Integer)
                    {
                        p.intValue = value.Value<int>();
                        return null;
                    }
                    int mask = 0;
                    var names = value as JArray;
                    if (names != null)
                    {
                        foreach (JToken n in names) mask |= LayerMask.GetMask(n.ToString());
                    }
                    else
                    {
                        mask = LayerMask.GetMask(value.ToString().Split(','));
                    }
                    p.intValue = mask;
                    return null;
                }
                case SerializedPropertyType.Enum:
                {
                    if (value.Type == JTokenType.Integer)
                    {
                        p.intValue = value.Value<int>();
                        return null;
                    }
                    string wanted = value.ToString().Replace(" ", "");
                    string[] names = p.enumNames;
                    for (int i = 0; i < names.Length; i++)
                    {
                        if (string.Equals(names[i], wanted, StringComparison.OrdinalIgnoreCase))
                        {
                            p.enumValueIndex = i;
                            return null;
                        }
                    }
                    string[] display = p.enumDisplayNames;
                    for (int i = 0; i < display.Length; i++)
                    {
                        if (string.Equals(display[i].Replace(" ", ""), wanted, StringComparison.OrdinalIgnoreCase))
                        {
                            p.enumValueIndex = i;
                            return null;
                        }
                    }
                    return "expected one of: " + string.Join(", ", names);
                }
                case SerializedPropertyType.Vector2:
                    if (!TryFloats(value, out f) || f.Length != 2) return "expected [x, y]";
                    p.vector2Value = new Vector2(f[0], f[1]);
                    return null;
                case SerializedPropertyType.Vector3:
                    if (!TryFloats(value, out f) || f.Length != 3) return "expected [x, y, z]";
                    p.vector3Value = new Vector3(f[0], f[1], f[2]);
                    return null;
                case SerializedPropertyType.Vector4:
                    if (!TryFloats(value, out f) || f.Length != 4) return "expected [x, y, z, w]";
                    p.vector4Value = new Vector4(f[0], f[1], f[2], f[3]);
                    return null;
                case SerializedPropertyType.Quaternion:
                    if (!TryFloats(value, out f) || (f.Length != 3 && f.Length != 4)) return "expected euler angles [x, y, z]";
                    p.quaternionValue = f.Length == 3 ? Quaternion.Euler(f[0], f[1], f[2]) : new Quaternion(f[0], f[1], f[2], f[3]);
                    return null;
                case SerializedPropertyType.Vector2Int:
                    if (!TryFloats(value, out f) || f.Length != 2) return "expected [x, y]";
                    p.vector2IntValue = new Vector2Int((int)f[0], (int)f[1]);
                    return null;
                case SerializedPropertyType.Vector3Int:
                    if (!TryFloats(value, out f) || f.Length != 3) return "expected [x, y, z]";
                    p.vector3IntValue = new Vector3Int((int)f[0], (int)f[1], (int)f[2]);
                    return null;
                case SerializedPropertyType.Rect:
                    if (!TryFloats(value, out f) || f.Length != 4) return "expected [x, y, width, height]";
                    p.rectValue = new Rect(f[0], f[1], f[2], f[3]);
                    return null;
                case SerializedPropertyType.Generic:
                {
                    var array = value as JArray;
                    if (p.isArray && array != null)
                    {
                        p.arraySize = array.Count;
                        for (int i = 0; i < array.Count; i++)
                        {
                            string error = Write(p.GetArrayElementAtIndex(i), array[i]);
                            if (error != null) return "element " + i + ": " + error;
                        }
                        return null;
                    }
                    var obj = value as JObject;
                    if (obj != null)
                    {
                        foreach (var pair in obj)
                        {
                            SerializedProperty child = FindRelative(p, pair.Key);
                            if (child == null) return "no field named " + pair.Key;
                            string error = Write(child, pair.Value);
                            if (error != null) return pair.Key + ": " + error;
                        }
                        return null;
                    }
                    return p.isArray ? "expected an array" : "expected an object with field values";
                }
            }
            return "property type " + p.propertyType + " is not supported";
        }

        public static string Friendly(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            return "m_" + char.ToUpperInvariant(name[0]) + name.Substring(1);
        }

        public static SerializedProperty FindRelative(SerializedProperty parent, string name)
        {
            return parent.FindPropertyRelative(name) ?? parent.FindPropertyRelative(Friendly(name));
        }

        public static SerializedProperty Find(SerializedObject so, string name)
        {
            return so.FindProperty(name) ?? so.FindProperty(Friendly(name));
        }

        public static string Read(SerializedProperty p)
        {
            switch (p.propertyType)
            {
                case SerializedPropertyType.Integer:
                case SerializedPropertyType.ArraySize:
                case SerializedPropertyType.Character:
                    return p.longValue.ToString(CultureInfo.InvariantCulture);
                case SerializedPropertyType.Boolean:
                    return p.boolValue ? "true" : "false";
                case SerializedPropertyType.Float:
                    return p.doubleValue.ToString("0.####", CultureInfo.InvariantCulture);
                case SerializedPropertyType.String:
                {
                    string s = p.stringValue ?? "";
                    if (s.Length > 120) s = s.Substring(0, 120) + "...";
                    return "\"" + s + "\"";
                }
                case SerializedPropertyType.Color:
                    return "#" + ColorUtility.ToHtmlStringRGBA(p.colorValue);
                case SerializedPropertyType.ObjectReference:
                {
                    UnityEngine.Object o = p.objectReferenceValue;
                    if (o == null) return "null";
                    string path = AssetDatabase.GetAssetPath(o);
                    if (!string.IsNullOrEmpty(path)) return o.name + " (" + o.GetType().Name + ", asset " + path + ")";
                    return o.name + " (" + o.GetType().Name + ", id=" + o.GetInstanceID() + ")";
                }
                case SerializedPropertyType.LayerMask:
                    return p.intValue.ToString(CultureInfo.InvariantCulture);
                case SerializedPropertyType.Enum:
                {
                    int index = p.enumValueIndex;
                    string[] names = p.enumNames;
                    return index >= 0 && index < names.Length ? names[index] : p.intValue.ToString(CultureInfo.InvariantCulture);
                }
                case SerializedPropertyType.Vector2:
                    return "(" + F(p.vector2Value.x) + ", " + F(p.vector2Value.y) + ")";
                case SerializedPropertyType.Vector3:
                    return V(p.vector3Value);
                case SerializedPropertyType.Vector4:
                {
                    Vector4 v = p.vector4Value;
                    return "(" + F(v.x) + ", " + F(v.y) + ", " + F(v.z) + ", " + F(v.w) + ")";
                }
                case SerializedPropertyType.Quaternion:
                    return "euler " + V(p.quaternionValue.eulerAngles);
                case SerializedPropertyType.Vector2Int:
                    return p.vector2IntValue.ToString();
                case SerializedPropertyType.Vector3Int:
                    return p.vector3IntValue.ToString();
                case SerializedPropertyType.Rect:
                    return p.rectValue.ToString();
                case SerializedPropertyType.Bounds:
                    return p.boundsValue.ToString();
                case SerializedPropertyType.Generic:
                    return p.isArray ? "array[" + p.arraySize + "]" : "{" + p.type + "}";
            }
            return "<" + p.propertyType + ">";
        }
    }
}
