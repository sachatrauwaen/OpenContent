using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using DotNetNuke.Security;
using Newtonsoft.Json.Linq;
using Satrabel.OpenContent.Components.Datasource;

namespace Satrabel.OpenContent.Components.Alpaca
{
    public static class AlpacaDataSanitizer
    {
        private const PortalSecurity.FilterFlag SanitizeFlags = PortalSecurity.FilterFlag.NoScripting;

        private static readonly Regex SafePropertyNameRegex = new Regex(
            "^[A-Za-z0-9_]{1,64}$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        public static bool IsSafePropertyName(string name)
        {
            return !string.IsNullOrEmpty(name) && SafePropertyNameRegex.IsMatch(name);
        }

        public static string SanitizeModuleTitle(string title)
        {
            if (string.IsNullOrEmpty(title))
                return title;
            return PortalSecurity.Instance.InputFilter(title, SanitizeFlags);
        }

        private sealed class SanitizeResult
        {
            public readonly List<string> UnknownProperties = new List<string>();
            public readonly List<string> TypeMismatches = new List<string>();

            public bool HasErrors
            {
                get { return UnknownProperties.Count > 0 || TypeMismatches.Count > 0; }
            }

            public string BuildMessage()
            {
                var parts = new List<string>();
                if (UnknownProperties.Count > 0)
                    parts.Add("properties that are not allowed: " + Summarize(UnknownProperties));
                if (TypeMismatches.Count > 0)
                    parts.Add("values of the wrong type: " + Summarize(TypeMismatches));
                return "Data contains " + string.Join("; ", parts);
            }

            private static string Summarize(List<string> items)
            {
                var list = string.Join(", ", items.Take(MaxReportedProperties));
                if (items.Count > MaxReportedProperties)
                    list += ", ... (" + items.Count + " in total)";
                return list;
            }
        }

        /// <summary>
        /// Sanitizes <paramref name="data"/> in place against the Alpaca schema/options.
        /// Nothing is silently dropped or passed through unfiltered: properties that are not declared in the schema,
        /// and values whose JSON type does not match the declared schema type, are logged and the whole payload
        /// is rejected with a <see cref="DataNotValidException"/>.
        /// Names of properties that ARE declared in the schema are trusted, whatever characters they contain.
        /// </summary>
        /// <exception cref="DataNotValidException">The data contains undeclared properties or values of the wrong type.</exception>
        public static JObject Sanitize(JObject data, JToken schema, JToken options)
        {
            if (data == null)
                return null;

            var schemaProps = schema?["properties"] as JObject;
            var optionsFields = options?["fields"] as JObject;

            if (schemaProps == null)
            {
                DeepSanitizeStrings(data);
                return data;
            }

            var result = new SanitizeResult();
            SanitizeProperties(data, schemaProps, optionsFields, "", result, true);

            if (result.HasErrors)
            {
                var message = result.BuildMessage();
                App.Services.Logger.Warn("Data rejected: " + message);
                throw new DataNotValidException(message);
            }

            return data;
        }

        private const int MaxReportedProperties = 10;

        private static void SanitizeProperties(
            JObject obj,
            JObject schemaProps,
            JObject optionsFields,
            string path,
            SanitizeResult result,
            bool isRoot)
        {
            foreach (var prop in obj.Properties().ToList())
            {
                if (isRoot && string.Equals(prop.Name, "ModuleTitle", StringComparison.OrdinalIgnoreCase))
                {
                    prop.Value = SanitizeModuleTitleToken(prop.Value);
                    continue;
                }

                var fieldSchema = schemaProps[prop.Name] as JObject;
                if (fieldSchema == null)
                {
                    result.UnknownProperties.Add(path + prop.Name);
                    continue;
                }

                var fieldOptions = optionsFields?[prop.Name] as JObject;
                prop.Value = SanitizeToken(prop.Value, fieldSchema, fieldOptions, path + prop.Name, result);
            }
        }

        private static JToken SanitizeModuleTitleToken(JToken value)
        {
            if (value == null || value.Type == JTokenType.Null)
                return value;

            if (value.Type == JTokenType.String)
                return SanitizeModuleTitle(value.Value<string>());

            var mlObject = value as JObject;
            if (mlObject != null)
            {
                foreach (var prop in mlObject.Properties())
                {
                    if (prop.Value?.Type == JTokenType.String)
                        prop.Value = SanitizeModuleTitle(prop.Value.Value<string>());
                }
            }

            return value;
        }

        private static JToken SanitizeToken(JToken value, JObject fieldSchema, JObject fieldOptions, string path, SanitizeResult result)
        {
            if (value == null || value.Type == JTokenType.Null)
                return value;

            var schemaType = GetSchemaType(fieldSchema);

            if (schemaType == "array")
            {
                var array = value as JArray;
                if (array == null)
                {
                    result.TypeMismatches.Add(path + " (expected array)");
                    return value;
                }

                var itemSchema = fieldSchema["items"] as JObject;
                var itemOptions = fieldOptions?["items"] as JObject;
                for (int i = 0; i < array.Count; i++)
                {
                    if (itemSchema != null)
                        array[i] = SanitizeToken(array[i], itemSchema, itemOptions, path + "[" + i + "]", result);
                    else
                        DeepSanitizeStrings(array[i]);
                }
                return value;
            }

            var isMultilanguage = IsMultilanguageField(fieldOptions);
            if (schemaType == "object" || (value is JObject && isMultilanguage))
            {
                var obj = value as JObject;
                if (obj == null)
                {
                    result.TypeMismatches.Add(path + " (expected object)");
                    return value;
                }

                if (isMultilanguage && !HasNestedSchemaProperties(fieldSchema))
                {
                    foreach (var prop in obj.Properties())
                    {
                        if (prop.Value?.Type == JTokenType.String)
                            prop.Value = FilterString(prop.Value.Value<string>());
                        else if (prop.Value is JContainer)
                            result.TypeMismatches.Add(path + "." + prop.Name + " (expected string)");
                    }
                    return value;
                }

                var nestedSchemaProps = fieldSchema["properties"] as JObject;
                var nestedOptionsFields = fieldOptions?["fields"] as JObject;
                if (nestedSchemaProps != null)
                    SanitizeProperties(obj, nestedSchemaProps, nestedOptionsFields, path + ".", result, false);
                else
                    DeepSanitizeStrings(obj);
                return value;
            }

            if (schemaType == "number" || schemaType == "integer")
            {
                if (!IsNumeric(value))
                    result.TypeMismatches.Add(path + " (expected " + schemaType + ")");
                return value;
            }

            if (schemaType == "boolean")
            {
                if (!IsBoolean(value))
                    result.TypeMismatches.Add(path + " (expected boolean)");
                return value;
            }

            if (value.Type == JTokenType.String)
                return FilterString(value.Value<string>());

            if (value is JContainer)
            {
                if (schemaType == "string")
                {
                    result.TypeMismatches.Add(path + " (expected string)");
                    return value;
                }

                // no usable type in the schema: filter every string we can find
                DeepSanitizeStrings(value);
            }

            return value;
        }

        /// <summary>
        /// Returns the lower-cased schema type, or null when it is missing or ambiguous
        /// (e.g. a union of several non-null types).
        /// </summary>
        private static string GetSchemaType(JObject fieldSchema)
        {
            var typeToken = fieldSchema?["type"];
            if (typeToken == null)
                return null;

            if (typeToken.Type == JTokenType.String)
                return typeToken.Value<string>().ToLowerInvariant();

            var types = typeToken as JArray;
            if (types == null)
                return null;

            var nonNull = types
                .Where(t => t.Type == JTokenType.String)
                .Select(t => t.Value<string>().ToLowerInvariant())
                .Where(t => t != "null")
                .Distinct()
                .ToList();
            return nonNull.Count == 1 ? nonNull[0] : null;
        }

        private static bool IsNumeric(JToken value)
        {
            switch (value.Type)
            {
                case JTokenType.Integer:
                case JTokenType.Float:
                    return true;
                case JTokenType.String:
                    // numeric strings (and the empty string of a cleared field) cannot carry markup
                    var text = value.Value<string>();
                    double parsed;
                    return string.IsNullOrWhiteSpace(text) ||
                           double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed);
                default:
                    return false;
            }
        }

        private static bool IsBoolean(JToken value)
        {
            switch (value.Type)
            {
                case JTokenType.Boolean:
                    return true;
                case JTokenType.String:
                    var text = value.Value<string>();
                    return string.IsNullOrWhiteSpace(text) ||
                           string.Equals(text, "true", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(text, "false", StringComparison.OrdinalIgnoreCase);
                default:
                    return false;
            }
        }

        private static bool HasNestedSchemaProperties(JObject fieldSchema)
        {
            var props = fieldSchema["properties"] as JObject;
            return props != null && props.HasValues;
        }

        private static bool IsMultilanguageField(JObject fieldOptions)
        {
            if (fieldOptions == null)
                return false;

            if (fieldOptions["multilanguage"]?.Type == JTokenType.Boolean &&
                fieldOptions["multilanguage"].Value<bool>())
                return true;

            var optType = fieldOptions["type"]?.Value<string>();
            return !string.IsNullOrEmpty(optType) &&
                   optType.StartsWith("ml", StringComparison.OrdinalIgnoreCase);
        }

        private static string FilterString(string value)
        {
            if (string.IsNullOrEmpty(value))
                return value;
            return PortalSecurity.Instance.InputFilter(value, SanitizeFlags);
        }

        private static void DeepSanitizeStrings(JToken token)
        {
            if (token == null)
                return;

            switch (token.Type)
            {
                case JTokenType.String:
                    var jValue = token as JValue;
                    if (jValue != null)
                        jValue.Value = FilterString(jValue.Value<string>());
                    break;
                case JTokenType.Object:
                    foreach (var prop in ((JObject)token).Properties())
                        DeepSanitizeStrings(prop.Value);
                    break;
                case JTokenType.Array:
                    foreach (var item in (JArray)token)
                        DeepSanitizeStrings(item);
                    break;
            }
        }
    }
}