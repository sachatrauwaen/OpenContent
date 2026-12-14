using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Caching;
using DotNetNuke.Common.Utilities;
using DotNetNuke.Entities.Modules;
using DotNetNuke.Services.Cache;
using DotNetNuke.Services.FileSystem;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Satrabel.OpenContent.Components.Alpaca;
using Satrabel.OpenContent.Components.Datasource;
using Satrabel.OpenContent.Components.Dnn;

namespace Satrabel.OpenContent.Components.Form
{
    public static class FormSubmitGuard
    {
        public const int MaxFilesPerSubmit = 10;
        public const int MaxFileBytes = 25_000_000;
        public const int MaxTotalBytesPerSubmit = 50_000_000;

        private const int RateLimitMaxRequests = 20;
        private const int RateLimitWindowSeconds = 600;

        private static readonly HashSet<string> UploadFieldTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "file", "mlfile", "file2", "image", "upload", "documents", "gallery"
        };

        public static bool TryGetFormContext(
            ModuleInfo activeModule,
            out JObject formDef,
            out JObject formSettingsJson,
            out string error)
        {
            formDef = null;
            formSettingsJson = null;
            error = null;

            if (activeModule == null)
            {
                error = "Module not found.";
                return false;
            }

            var settings = activeModule.OpenContentSettings();
            if (!settings.TemplateAvailable || !OpenContentUtils.FormExist(settings.TemplateDir))
            {
                error = "This module does not have a form definition.";
                return false;
            }

            string jsonSettings = activeModule.ModuleSettings["formsettings"] as string;
            if (string.IsNullOrWhiteSpace(jsonSettings))
            {
                error = "Form settings are not configured.";
                return false;
            }

            try
            {
                formSettingsJson = JObject.Parse(jsonSettings);
            }
            catch (JsonReaderException)
            {
                error = "Form settings are invalid.";
                return false;
            }

            if (!(formSettingsJson["Settings"] is JObject))
            {
                error = "Form settings are incomplete.";
                return false;
            }

            formDef = new FormBuilder(settings.TemplateDir).BuildForm("form");
            if (!(formDef?["schema"] is JObject))
            {
                error = "Form definition schema is missing.";
                return false;
            }

            return true;
        }

        public static bool IsFormSubmitAllowed(IDataSource ds, DataSourceContext dsContext, IDataItem dsItem)
        {
            if (ds == null)
                return false;

            var actionsDs = ds as IDataActions;
            if (actionsDs != null)
                return OpenContentWriteUtils.IsAllowedDataSourceAction(ds, dsContext, dsItem, "FormSubmit");

            return true;
        }

        public static HashSet<string> GetAllowedMultipartKeys(JObject formDef)
        {
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (formDef == null)
                return keys;

            var schema = formDef["schema"] as JObject;
            var options = formDef["options"] as JObject;
            if (schema == null)
                return keys;

            WalkUploadFields(schema, options?["fields"] as JObject, keys);
            return keys;
        }

        private static void WalkUploadFields(JObject schemaNode, JObject optionsFields, HashSet<string> keys)
        {
            var properties = schemaNode?["properties"] as JObject;
            if (properties == null)
                return;

            foreach (var prop in properties.Properties())
            {
                var fieldOptions = optionsFields?[prop.Name] as JObject;
                var fieldSchema = prop.Value as JObject;

                if (fieldOptions != null && IsUploadFieldType(fieldOptions["type"]?.Value<string>()))
                {
                    AddMultipartKeyVariants(keys, prop.Name);
                }

                if (fieldSchema != null)
                {
                    var nestedOptions = fieldOptions?["fields"] as JObject;
                    if (string.Equals(fieldSchema["type"]?.Value<string>(), "object", StringComparison.OrdinalIgnoreCase))
                        WalkUploadFields(fieldSchema, nestedOptions, keys);

                    if (string.Equals(fieldSchema["type"]?.Value<string>(), "array", StringComparison.OrdinalIgnoreCase))
                    {
                        var itemSchema = fieldSchema["items"] as JObject;
                        var itemOptions = fieldOptions?["items"] as JObject;
                        if (itemSchema != null)
                        {
                            if (itemOptions != null && IsUploadFieldType(itemOptions["type"]?.Value<string>()))
                                AddMultipartKeyVariants(keys, prop.Name);
                            WalkUploadFields(itemSchema, itemOptions?["fields"] as JObject, keys);
                        }
                    }
                }
            }
        }

        private static bool IsUploadFieldType(string optType)
        {
            return !string.IsNullOrEmpty(optType) && UploadFieldTypes.Contains(optType);
        }

        private static void AddMultipartKeyVariants(HashSet<string> keys, string fieldName)
        {
            keys.Add(fieldName);
            keys.Add(fieldName + "_files[]");
        }

        public static bool TryAcquireRateLimit(int portalId, int moduleId, string ip)
        {
            if (string.IsNullOrWhiteSpace(ip))
                ip = "unknown";

            var cacheKey = string.Format("OpenContent:FormSubmit:{0}:{1}:{2}", portalId, moduleId, ip);
            var cached = DataCache.GetCache(cacheKey);
            int count = cached == null ? 0 : Convert.ToInt32(cached);

            if (count >= RateLimitMaxRequests)
                return false;

            DataCache.SetCache(
                cacheKey,
                count + 1,
                (DNNCacheDependency)null,
                DateTime.Now.AddSeconds(RateLimitWindowSeconds),
                Cache.NoSlidingExpiration,
                CacheItemPriority.Default,
                null);
            return true;
        }

        public static bool IsMultipartKeyAllowed(string multipartKey, HashSet<string> allowedKeys)
        {
            if (string.IsNullOrEmpty(multipartKey) || allowedKeys == null || allowedKeys.Count == 0)
                return false;

            if (allowedKeys.Contains(multipartKey))
                return true;

            const string suffix = "_files[]";
            if (multipartKey.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                var baseName = multipartKey.Substring(0, multipartKey.Length - suffix.Length);
                return allowedKeys.Contains(baseName);
            }

            return false;
        }

        public static void DeleteStagedFormFiles(IEnumerable<int> fileIds, int portalId)
        {
            if (fileIds == null)
                return;

            var fileManager = FileManager.Instance;
            foreach (var fileId in fileIds.Distinct())
            {
                try
                {
                    var file = fileManager.GetFile(fileId);
                    if (file != null && file.PortalId == portalId)
                        fileManager.DeleteFile(file);
                }
                catch (Exception ex)
                {
                    App.Services.Logger.Warn($"Failed to delete staged form file id {fileId}: {ex.Message}");
                }
            }
        }
    }
}