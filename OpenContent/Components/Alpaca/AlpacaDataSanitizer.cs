using System;
using System.Linq;
using System.Text.RegularExpressions;
using DotNetNuke.Security;
using Newtonsoft.Json.Linq;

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

            foreach (var prop in data.Properties().ToList())
            {
                if (string.Equals(prop.Name, "ModuleTitle", StringComparison.OrdinalIgnoreCase))
                {
                    prop.Value = SanitizeModuleTitleToken(prop.Value);
                    continue;
                }

                var fieldSchema = schemaProps[prop.Name] as JObject;
                if (fieldSchema == null || !IsSafePropertyName(prop.Name))
                {
                    prop.Remove();
                    continue;
                }

                var fieldOptions = optionsFields?[prop.Name] as JObject;
                prop.Value = SanitizeToken(prop.Value, fieldSchema, fieldOptions);
            }

            return data;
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

        private static JToken SanitizeToken(JToken value, JObject fieldSchema, JObject fieldOptions)
        {
            if (value == null || value.Type == JTokenType.Null)
                return value;

            var schemaType = fieldSchema["type"]?.Value<string>();
            if (string.Equals(schemaType, "array", StringComparison.OrdinalIgnoreCase))
            {
                var array = value as JArray;
                if (array != null)
                {
                    var itemSchema = fieldSchema["items"] as JObject;
                    var itemOptions = fieldOptions?["items"] as JObject;
                    for (int i = 0; i < array.Count; i++)
                    {
                        if (itemSchema != null)
                            array[i] = SanitizeToken(array[i], itemSchema, itemOptions);
                        else
                            DeepSanitizeStrings(array[i]);
                    }
                }
                return value;
            }

            if (string.Equals(schemaType, "object", StringComparison.OrdinalIgnoreCase) ||
                (value is JObject && IsMultilanguageField(fieldOptions)))
            {
                var obj = value as JObject;
                if (obj != null)
                {
                    if (IsMultilanguageField(fieldOptions) && !HasNestedSchemaProperties(fieldSchema))
                    {
                        foreach (var prop in obj.Properties())
                        {
                            if (prop.Value?.Type == JTokenType.String)
                                prop.Value = FilterString(prop.Value.Value<string>());
                        }
                        return value;
                    }

                    var nestedSchemaProps = fieldSchema["properties"] as JObject;
                    var nestedOptionsFields = fieldOptions?["fields"] as JObject;
                    if (nestedSchemaProps != null)
                    {
                        foreach (var prop in obj.Properties().ToList())
                        {
                            var nestedSchema = nestedSchemaProps[prop.Name] as JObject;
                            if (nestedSchema == null || !IsSafePropertyName(prop.Name))
                            {
                                prop.Remove();
                                continue;
                            }

                            var nestedOptions = nestedOptionsFields?[prop.Name] as JObject;
                            prop.Value = SanitizeToken(prop.Value, nestedSchema, nestedOptions);
                        }
                    }
                    else
                        DeepSanitizeStrings(obj);
                }
                return value;
            }

            if (IsNonStringSchemaType(schemaType))
                return value;

            if (value.Type == JTokenType.String)
                return FilterString(value.Value<string>());

            return value;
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

        private static bool IsNonStringSchemaType(string schemaType)
        {
            return string.Equals(schemaType, "boolean", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(schemaType, "number", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(schemaType, "integer", StringComparison.OrdinalIgnoreCase);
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