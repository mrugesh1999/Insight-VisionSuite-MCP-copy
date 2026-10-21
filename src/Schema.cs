using System.Collections.Generic;
using System.Linq;

namespace IsvsMcp
{
    /// <summary>Tiny helpers for building JSON Schemas for tool inputs.</summary>
    public static class S
    {
        public static JsonObject Object(JsonObject properties, params string[] required)
        {
            var o = Json.Obj("type", "object", "properties", properties);
            if (required.Length > 0) o["required"] = required.Cast<object>().ToList();
            o["additionalProperties"] = false;
            return o;
        }

        public static JsonObject Props(params object[] kv) { return Json.Obj(kv); }

        public static JsonObject Str(string description) { return Json.Obj("type", "string", "description", description); }

        /// <summary>One string or a list of strings.</summary>
        public static JsonObject StrOrArray(string description)
        {
            return Json.Obj("description", description, "anyOf", Json.Arr(Json.Obj("type", "string"), Json.Obj("type", "array", "items", Json.Obj("type", "string"))));
        }

        public static JsonObject Enum(string description, params string[] values)
        {
            return Json.Obj("type", "string", "description", description, "enum", values.Cast<object>().ToList());
        }

        public static JsonObject Int(string description, int? min = null, int? max = null)
        {
            var o = Json.Obj("type", "integer", "description", description);
            if (min.HasValue) o["minimum"] = min.Value;
            if (max.HasValue) o["maximum"] = max.Value;
            return o;
        }

        public static JsonObject Num(string description) { return Json.Obj("type", "number", "description", description); }
        public static JsonObject Bool(string description) { return Json.Obj("type", "boolean", "description", description); }

        public static JsonObject Array(JsonObject items, string description)
        {
            return Json.Obj("type", "array", "items", items, "description", description);
        }

        public static JsonObject StrArray(string description)
        {
            return Array(Json.Obj("type", "string"), description);
        }

        public static JsonObject FreeObject(string description)
        {
            return Json.Obj("type", "object", "description", description, "additionalProperties", true);
        }

        /// <summary>An object of text values under any keys, e.g. {image name: verdict}.</summary>
        public static JsonObject StrMap(string description)
        {
            return Json.Obj("type", "object", "description", description, "additionalProperties", Json.Obj("type", "string"));
        }
    }
}
