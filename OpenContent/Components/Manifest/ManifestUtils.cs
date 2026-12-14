using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Satrabel.OpenContent.Components.Json;

namespace Satrabel.OpenContent.Components.Manifest
{
    public static class ManifestUtils
    {
        #region Manifest Factory

        internal static Manifest GetManifest(TemplateKey templateKey)
        {
            TemplateManifest templateManifest;
            var manifest = GetManifest(templateKey, out templateManifest);
            return manifest;
        }

        internal static Manifest GetManifest(TemplateKey templateKey, out TemplateManifest templateManifest)
        {
            templateManifest = null;
            if (templateKey == null) return null;

            Manifest manifest;
            if (templateKey.Extention == "manifest")
            {
                manifest = LoadManifestFileFromCacheOrDisk(templateKey.TemplateDir);
                //todo downgrade template directories that stop using manifests
            }
            else
            {
                //todo upgrade template directories that start using manifests
                //manifest = GetFileManifest(templateKey.TemplateDir);
                //if (manifest == null)
                //    manifest = GetVirtualManifest(templateKey);
                //else if (manifest.Templates == null)
                manifest = GetVirtualManifest(templateKey);
            }

            if (manifest != null && manifest.HasTemplates)
            {
                //store some info into the Manifest object and its templates for backlink reference
                manifest.ManifestDir = templateKey.TemplateDir;
                foreach (KeyValuePair<string, TemplateManifest> keyValuePair in manifest.Templates)
                {
                    keyValuePair.Value.SetSource(new TemplateKey(templateKey, keyValuePair.Key));
                }
                //get the requested template by Key
                templateManifest = manifest.GetTemplateManifest(templateKey);
            }
            return manifest;
        }

        internal static Manifest LoadManifestFileFromCacheOrDisk(FolderUri folder)
        {
            try
            {
                var file = new FileUri(folder, "manifest.json");
                var manifest = JsonUtils.LoadJsonFileFromCacheOrDisk<Manifest>(file);
                return manifest;
            }
            catch (Exception ex)
            {
                App.Services.Logger.Error($"Failed to load manifest from folder {folder.UrlFolder}. Error: {ex}");
                throw;
            }
        }

        internal static TemplateManifest ToTemplateManifest(this FileUri templateUri)
        {
            TemplateManifest templateManifest;
            GetManifest(new TemplateKey(templateUri), out templateManifest);
            return templateManifest;
        }

        internal static FileUri MainTemplateUri(this TemplateManifest templateUri)
        {
            return templateUri?.Main == null ? null : new FileUri(templateUri.ManifestFolderUri, templateUri.Main.Template);
        }

        internal static FileUri DetailTemplateUri(this TemplateManifest templateUri)
        {
            return templateUri?.Detail == null ? null : new FileUri(templateUri.ManifestFolderUri, templateUri.Detail.Template);
        }

        private static Manifest GetVirtualManifest(TemplateKey templeteKey)
        {
            /*
            string content = @"
                                    {
                                        ""editWitoutPostback"": false,
                                        ""templates"": {
                                            ""{{templatekey}}"": {
                                                ""type"": ""single"",
                                                ""title"": ""{{templatekey}}"",
                                                ""main"": {
                                                    ""template"": ""{{templatekey}}{{templateextention}}"",
                                                    ""schemaInTemplate"": false,
                                                    ""optionsInTemplate"": false,
                                                    ""clientSideData"": false
                                                }
                                            }
                                        }
                                    }
                                ";

            content = content.Replace("{{templatekey}}", templeteKey.ShortKey);
            content = content.Replace("{{templateextention}}", templeteKey.Extention);
            var manifest = JsonConvert.DeserializeObject<Manifest>(content);
            */
            var manifest = new Manifest();
            manifest.EditWitoutPostback = false;
            manifest.Templates = new Dictionary<string, TemplateManifest>();
            manifest.Templates.Add(templeteKey.ShortKey, new TemplateManifest()
            {
                Type = "single",
                Title = templeteKey.ShortKey,
                ClientSideData = false,
                Main = new TemplateFiles()
                {
                    Template = templeteKey.ShortKey + templeteKey.Extention,
                    SchemaInTemplate = false,
                    OptionsInTemplate = false
                }
            });
            return manifest;
        }

        #endregion

        internal static bool SettingsNeeded(this TemplateManifest template)
        {
            var schemaFileUri = new FileUri(template.ManifestFolderUri.UrlFolder, template.Key.ShortKey + "-schema.json");
            if (schemaFileUri.FileExists)
                return true;

            return false;
        }
        internal static bool DataNeeded(this TemplateManifest template)
        {
            string prefix = (string.IsNullOrEmpty(template.Collection) || template.Collection == "Items") ? "" : template.Collection + "-";
            var schemaFileUri = new FileUri(template.ManifestFolderUri.UrlFolder, prefix + "schema.json");
            if (schemaFileUri.FileExists)
                return true;

            return false;
        }
        internal static bool QueryAvailable(this TemplateManifest template)
        {
            var schemaFileUri = new FileUri(template.ManifestFolderUri.UrlFolder, "query-schema.json");
            if (schemaFileUri.FileExists)
                return true;

            return false;
        }

        internal static string GetEditRole(this Manifest manifest)
        {
            return manifest == null ? "" : manifest.EditRole;
        }

        internal static bool GetEditRoleAllItems(this Manifest manifest)
        {
            return manifest == null ? false : manifest.EditRoleAllItems;
        }

        internal static string GetCollectionEditRole(this Manifest manifest, string collection)
        {
            var role = GetCollectionPermissionString(manifest, collection, "editRole");
            return !string.IsNullOrEmpty(role) ? role : manifest.GetEditRole();
        }

        internal static bool GetCollectionEditRoleAllItems(this Manifest manifest, string collection)
        {
            var entry = GetCollectionPermissionEntry(manifest, collection);
            if (entry?["editRoleAllItems"] != null)
                return entry["editRoleAllItems"].Value<bool>();
            return manifest.GetEditRoleAllItems();
        }

        internal static string GetCollectionViewRole(this Manifest manifest, string collection)
        {
            return GetCollectionPermissionString(manifest, collection, "viewRole");
        }

        private static string GetCollectionPermissionString(Manifest manifest, string collection, string propertyName)
        {
            var entry = GetCollectionPermissionEntry(manifest, collection);
            return entry?[propertyName]?.Value<string>();
        }

        private static JObject GetCollectionPermissionEntry(Manifest manifest, string collection)
        {
            if (manifest?.Permissions == null || string.IsNullOrEmpty(collection))
                return null;

            var collections = manifest.Permissions["collections"] as JObject;
            if (collections == null)
                return null;

            foreach (var prop in collections.Properties())
            {
                if (string.Equals(prop.Name, collection, StringComparison.OrdinalIgnoreCase))
                    return prop.Value as JObject;
            }

            return null;
        }
    }
}