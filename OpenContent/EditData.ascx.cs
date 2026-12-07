#region Copyright

// 
// Copyright (c) 2015
// by Satrabel
// 

#endregion

#region Using Statements

using System;
using DotNetNuke.Entities.Modules;
using DotNetNuke.Common;
using System.Web.UI.WebControls;
using System.IO;
using Satrabel.OpenContent.Components;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Satrabel.OpenContent.Components.Alpaca;
using Satrabel.OpenContent.Components.Datasource;
using Satrabel.OpenContent.Components.Files;
using Satrabel.OpenContent.Components.Form;
using Satrabel.OpenContent.Components.Json;
using Satrabel.OpenContent.Components.Manifest;

#endregion

namespace Satrabel.OpenContent
{

    public partial class EditData : PortalModuleBase
    {
        private const string DATATYPE_DATA = "Data";
        private const string DATATYPE_SETTINGS = "Settings";
        private const string DATATYPE_FORMSETTINGS = "FormSettings";
        private const string DATATYPE_FILTER = "Filter";

        #region Event Handlers

        protected override void OnInit(EventArgs e)
        {
            base.OnInit(e);
            cmdSave.Click += cmdSave_Click;
            cmdSaveDefault.Click += cmdSaveDefault_Click;
            cmdSaveClose.Click += cmdSaveClose_Click;
            cmdCancel.Click += cmdCancel_Click;
            cmdImport.Click += cmdImport_Click;
            cmdRestApi.NavigateUrl = Globals.NavigateURL("Swagger", "mid=" + ModuleContext.ModuleId) + "?popUp=true";
            //ServicesFramework.Instance.RequestAjaxScriptSupport();
            //ServicesFramework.Instance.RequestAjaxAntiForgerySupport();
            sourceList.SelectedIndexChanged += sourceList_SelectedIndexChanged;
            ddlVersions.SelectedIndexChanged += ddlVersions_SelectedIndexChanged;
        }

        private void cmdSaveClose_Click(object sender, EventArgs e)
        {
            if (TrySaveCurrentSource())
                Response.Redirect(Globals.NavigateURL(), true);
        }

        private void cmdImport_Click(object sender, EventArgs e)
        {
            OpenContentSettings settings = this.OpenContentSettings();

            switch (sourceList.SelectedValue)
            {
                case DATATYPE_DATA:
                    {
                        txtSource.Text = File.ReadAllText(settings.TemplateDir.PhysicalFullDirectory + "\\data.json");
                    }
                    break;
            }
        }
        private void ddlVersions_SelectedIndexChanged(object sender, EventArgs e)
        {

            OpenContentSettings settings = this.OpenContentSettings();
            int modId = settings.IsOtherModule ? settings.ModuleId : ModuleId;
            var ds = DataSourceManager.GetDataSource("OpenContent");
            var dsContext = new DataSourceContext()
            {
                ModuleId = modId,
                ActiveModuleId = ModuleContext.ModuleId,
                TemplateFolder = settings.TemplateDir.FolderPath,
                PortalId = ModuleContext.PortalId,
                CurrentCultureCode = DnnLanguageUtils.GetCurrentCultureCode(),
                Single = true
            };
            var dsItem = ds.Get(dsContext, null);
            if (dsItem != null)
            {
                var ticks = long.Parse(ddlVersions.SelectedValue);
                var ver = ds.GetVersion(dsContext, dsItem, new DateTime(ticks));
                //var ver = data.Versions.Single(v => v.CreatedOnDate == d);
                txtSource.Text = ver.ToString();
            }
        }
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (!Page.IsPostBack)
            {
                InitEditor();
            }
        }
        private void InitEditor()
        {
            LoadFiles();
            DisplayFile(DATATYPE_DATA);
        }

        private void DisplayFile(string selectedDataType)
        {
            cmdImport.Visible = false;
            string json = string.Empty;
            switch (selectedDataType)
            {
                case DATATYPE_DATA:
                    {
                        TemplateManifest template = null;
                        var module = OpenContentModuleConfig.Create(this.ModuleConfiguration, PortalSettings);
                        var manifest = module.Settings.Manifest;
                        TemplateManifest templateManifest = module.Settings.Template;
                        string editRole = manifest.GetEditRole();
                        bool listMode = templateManifest != null && templateManifest.IsListTemplate;

                        IDataSource ds = DataSourceManager.GetDataSource(module.Settings.Manifest.DataSource);
                        var dsContext = OpenContentUtils.CreateDataContext(module);
                        OpenContentSettings settings = module.Settings;
                        if (settings.TemplateAvailable)
                        {
                            template = settings.Template;
                        }

                        if (template != null && template.IsListTemplate)
                        {
                            ddlVersions.Visible = false;
                            cmdRestApi.Visible = true;
                            string itemId = Request.QueryString["id"];
                            if (!string.IsNullOrEmpty(itemId))
                            {
                                var dsItem = ds.Get(dsContext, itemId);

                                if (dsItem != null)
                                {
                                    json = dsItem.Data.ToString();
                                    var versions = ds.GetVersions(dsContext, dsItem);
                                    if (versions != null)
                                        foreach (var ver in versions)
                                        {
                                            ddlVersions.Items.Add(new ListItem()
                                            {
                                                //Text = ver.CreatedOnDate.ToShortDateString() + " " + ver.CreatedOnDate.ToShortTimeString(),
                                                //Value = ver.CreatedOnDate.Ticks.ToString()
                                                Text = ver["text"].ToString(),
                                                Value = ver["ticks"].ToString()
                                            });
                                        }
                                }
                            }
                            else
                            {
                                var dataList = ds.GetAll(dsContext, null);
                                if (dataList != null)
                                {
                                    JArray lst = new JArray();
                                    foreach (var item in dataList.Items)
                                    {
                                        lst.Add(item.Data);
                                    }
                                    json = lst.ToString();
                                }
                            }
                        }
                        else
                        {
                            ddlVersions.Visible = true;
                            cmdRestApi.Visible = false;
                            dsContext.Single = true;
                            var dsItem = ds.Get(dsContext, null);
                            if (dsItem != null)
                            {
                                json = dsItem.Data.ToString();
                                var versions = ds.GetVersions(dsContext, dsItem);
                                if (versions != null)
                                    foreach (var ver in versions)
                                    {
                                        ddlVersions.Items.Add(new ListItem()
                                        {
                                            //Text = ver.CreatedOnDate.ToShortDateString() + " " + ver.CreatedOnDate.ToShortTimeString(),
                                            //Value = ver.CreatedOnDate.Ticks.ToString()
                                            Text = ver["text"].ToString(),
                                            Value = ver["ticks"].ToString()
                                        });
                                    }
                            }
                        }
                        cmdImport.Visible = string.IsNullOrEmpty(json) && File.Exists(settings.TemplateDir.PhysicalFullDirectory + "\\data.json");
                    }

                    break;
                case DATATYPE_SETTINGS:
                    json = ModuleContext.Settings["data"] as string;
                    break;
                case DATATYPE_FORMSETTINGS:
                    json = ModuleContext.Settings["formsettings"] as string;
                    break;
                case DATATYPE_FILTER:
                    json = ModuleContext.Settings["query"] as string;
                    break;
                default:
                    {
                        var module = OpenContentModuleConfig.Create(this.ModuleConfiguration, PortalSettings);
                        var manifest = module.Settings.Manifest;
                        TemplateManifest templateManifest = module.Settings.Template;
                        string editRole = manifest.GetEditRole();
                        bool listMode = templateManifest != null && templateManifest.IsListTemplate;

                        IDataSource ds = DataSourceManager.GetDataSource(module.Settings.Manifest.DataSource);
                        var dsContext = OpenContentUtils.CreateDataContext(module);
                        string key = selectedDataType;
                        var dataManifest = manifest.GetAdditionalData(key);

                        var dsItem = ds.GetData(dsContext, dataManifest.ScopeType, dataManifest.StorageKey ?? key);
                        json = dsItem == null ? "" : dsItem.Data.ToString();
                        break;
                    }
            }
            txtSource.Text = json;
        }

        private void LoadFiles()
        {
            TemplateManifest template = ModuleContext.OpenContentSettings().Template;
            sourceList.Items.Clear();
            sourceList.Items.Add(new ListItem(DATATYPE_DATA, DATATYPE_DATA));
            sourceList.Items.Add(new ListItem(DATATYPE_SETTINGS, DATATYPE_SETTINGS));
            sourceList.Items.Add(new ListItem(DATATYPE_FILTER, DATATYPE_FILTER));
            if (template?.Manifest != null && template.Manifest.AdditionalDataDefined())
            {
                foreach (var addData in template.Manifest.AdditionalDataDefinition)
                {
                    string title = string.IsNullOrEmpty(addData.Value.Title) ? addData.Key : addData.Value.Title;
                    sourceList.Items.Add(new ListItem(title, addData.Key));
                }
            }
            sourceList.Items.Add(new ListItem(DATATYPE_FORMSETTINGS, DATATYPE_FORMSETTINGS));
        }

        protected void cmdSave_Click(object sender, EventArgs e)
        {
            TrySaveCurrentSource();
        }

        /// <summary>
        /// Host-only raw JSON editor; persists through the same parse + Alpaca sanitization as the module APIs.
        /// </summary>
        private bool TrySaveCurrentSource()
        {
            try
            {
                switch (sourceList.SelectedValue)
                {
                    case DATATYPE_DATA:
                        SaveData();
                        break;
                    case DATATYPE_SETTINGS:
                        SaveSettings();
                        break;
                    case DATATYPE_FORMSETTINGS:
                        SaveFormSettings();
                        break;
                    case DATATYPE_FILTER:
                        SaveFilter();
                        break;
                    default:
                        SaveAdditionalData(sourceList.SelectedValue);
                        break;
                }
                return true;
            }
            catch (JsonReaderException ex)
            {
                ShowSaveError("Invalid JSON: " + ex.Message);
                return false;
            }
            catch (JsonSerializationException ex)
            {
                ShowSaveError("Invalid JSON: " + ex.Message);
                return false;
            }
            catch (IOException ex)
            {
                ShowSaveError(ex.Message);
                return false;
            }
            catch (DataNotValidException ex)
            {
                ShowSaveError(ex.Message);
                return false;
            }
        }

        protected void cmdSaveDefault_Click(object sender, EventArgs e)
        {
            try
            {
                var module = OpenContentModuleConfig.Create(ModuleConfiguration, PortalSettings);
                var template = module.Settings.Template;
                if (template == null)
                    return;

                string templateDir = template.MainTemplateUri().PhysicalFullDirectory;
                switch (sourceList.SelectedValue)
                {
                    case DATATYPE_DATA:
                        if (template.IsListTemplate)
                        {
                            string itemId = Request.QueryString["id"];
                            if (!string.IsNullOrEmpty(itemId))
                            {
                                var itemJson = ParseSanitizedDataItem(module);
                                WriteTemplateFile(templateDir, "data.json", itemJson.ToString(Formatting.None));
                            }
                            else if (!string.IsNullOrEmpty(txtSource.Text))
                            {
                                var lst = JArray.Parse(txtSource.Text);
                                var first = lst[0] as JObject;
                                if (lst.Count > 0 && first != null)
                                {
                                    var sanitized = SanitizeDataObject(module, first);
                                    WriteTemplateFile(templateDir, "data.json", sanitized.ToString(Formatting.None));
                                }
                            }
                        }
                        else if (!string.IsNullOrEmpty(txtSource.Text))
                        {
                            var itemJson = ParseSanitizedDataItem(module);
                            WriteTemplateFile(templateDir, "data.json", itemJson.ToString(Formatting.None));
                        }
                        break;
                    case DATATYPE_SETTINGS:
                        if (!string.IsNullOrEmpty(txtSource.Text))
                        {
                            var settingsJson = ParseSanitizedModuleSettings(module);
                            WriteTemplateFile(templateDir, template.Key.ShortKey + "-data.json", settingsJson.ToString(Formatting.None));
                        }
                        break;
                    case DATATYPE_FILTER:
                        if (!string.IsNullOrEmpty(txtSource.Text))
                        {
                            var filterJson = ParseSanitizedQuerySettings(module);
                            WriteTemplateFile(templateDir, "filter-data.json", filterJson.ToString(Formatting.None));
                        }
                        break;
                }
            }
            catch (JsonReaderException ex)
            {
                ShowSaveError("Invalid JSON: " + ex.Message);
            }
            catch (IOException ex)
            {
                ShowSaveError(ex.Message);
            }
            catch (DataNotValidException ex)
            {
                ShowSaveError(ex.Message);
            }
        }

        private void ShowSaveError(string message)
        {
            DotNetNuke.UI.Skins.Skin.AddModuleMessage(
                this,
                message,
                DotNetNuke.UI.Skins.Controls.ModuleMessage.ModuleMessageType.RedError);
        }

        private static void WriteTemplateFile(string templateDirectory, string fileName, string content)
        {
            if (string.IsNullOrWhiteSpace(templateDirectory) || string.IsNullOrWhiteSpace(fileName))
                throw new IOException("Template path is not available.");

            if (fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || fileName.Contains(".."))
                throw new IOException("Invalid template file name.");

            string baseDir = Path.GetFullPath(templateDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar);
            string fullPath = Path.GetFullPath(Path.Combine(templateDirectory, fileName));
            if (!fullPath.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Template file path is outside the template folder.");

            File.WriteAllText(fullPath, content);
        }

        private JObject ParseSanitizedDataItem(OpenContentModuleConfig module)
        {
            var json = txtSource.Text.ToJObject("Saving txtSource") as JObject;
            if (json == null)
                throw new JsonReaderException("Content must be a JSON object.");
            return SanitizeDataObject(module, json);
        }

        private JObject SanitizeDataObject(OpenContentModuleConfig module, JObject json)
        {
            IDataSource ds = DataSourceManager.GetDataSource(module.Settings.Manifest.DataSource);
            var dsContext = OpenContentUtils.CreateDataContext(module, UserInfo.UserID);
            return OpenContentWriteUtils.SanitizeItemData(ds, dsContext, json);
        }

        private JObject ParseSanitizedModuleSettings(OpenContentModuleConfig module)
        {
            var json = txtSource.Text.ToJObject("module settings json") as JObject;
            if (json == null)
                throw new JsonReaderException("Settings must be a JSON object.");

            string template = ModuleContext.Settings["template"] as string;
            if (string.IsNullOrEmpty(template))
            {
                var clone = (JObject)json.DeepClone();
                AlpacaDataSanitizer.Sanitize(clone, null, null);
                return clone;
            }

            var templateUri = new FileUri(template);
            string formKey = templateUri.FileNameWithoutExtension;
            var culture = DnnLanguageUtils.GetCurrentCultureCode();
            var formDef = new FormBuilder(templateUri).BuildForm(formKey, culture);
            return OpenContentWriteUtils.SanitizeWithDefinition(json, formDef);
        }

        private JObject ParseSanitizedQuerySettings(OpenContentModuleConfig module)
        {
            var json = txtSource.Text.ToJObject("query settings json") as JObject;
            if (json == null)
                throw new JsonReaderException("Filter settings must be a JSON object.");

            var settings = module.Settings;
            var formDef = new FormBuilder(settings.TemplateDir).BuildQuerySettings(settings.Template.Collection);
            return OpenContentWriteUtils.SanitizeWithDefinition(json, formDef);
        }

        private JObject ParseSanitizedFormSettings()
        {
            var json = txtSource.Text.ToJObject("form settings json") as JObject;
            if (json == null)
                throw new JsonReaderException("Form settings must be a JSON object.");

            var folder = new FolderUri("~/DesktopModules/OpenContent");
            var culture = DnnLanguageUtils.GetCurrentCultureCode();
            var formDef = new FormBuilder(folder).BuildForm("formsettings", culture);
            return OpenContentWriteUtils.SanitizeWithDefinition(json, formDef);
        }

        private JObject ParseSanitizedAdditionalData(OpenContentModuleConfig module, string key)
        {
            var json = txtSource.Text.ToJObject("additional data json") as JObject;
            if (json == null)
                throw new JsonReaderException("Additional data must be a JSON object.");

            OpenContentSettings settings = this.OpenContentSettings();
            int modId = settings.IsOtherModule ? settings.ModuleId : ModuleId;
            var manifest = settings.Manifest;
            var ds = DataSourceManager.GetDataSource(manifest.DataSource);
            var dsContext = new DataSourceContext
            {
                PortalId = PortalSettings.PortalId,
                CurrentCultureCode = DnnLanguageUtils.GetCurrentCultureCode(),
                TabId = TabId,
                ModuleId = modId,
                TabModuleId = TabModuleId,
                UserId = UserInfo.UserID,
                TemplateFolder = settings.TemplateDir.FolderPath,
                Config = manifest.DataSourceConfig,
            };
            var alpaca = ds.GetDataAlpaca(dsContext, true, true, false, key);
            return OpenContentWriteUtils.SanitizeWithDefinition(json, alpaca);
        }

        private void SaveAdditionalData(string key)
        {
            var module = OpenContentModuleConfig.Create(this.ModuleConfiguration, PortalSettings);
            OpenContentSettings settings = this.OpenContentSettings();
            int modId = settings.IsOtherModule ? settings.ModuleId : ModuleId;
            var manifest = settings.Manifest;
            var dataManifest = manifest.GetAdditionalData(key);
            var ds = DataSourceManager.GetDataSource(manifest.DataSource);
            var dsContext = new DataSourceContext()
            {
                PortalId = PortalSettings.PortalId,
                CurrentCultureCode = DnnLanguageUtils.GetCurrentCultureCode(),
                TabId = TabId,
                ModuleId = modId,
                TabModuleId = this.TabModuleId,
                UserId = UserInfo.UserID,
                TemplateFolder = settings.TemplateDir.FolderPath,
                Config = manifest.DataSourceConfig,
                //Options = reqOptions
            };
            var dsItem = ds.GetData(dsContext, dataManifest.ScopeType, dataManifest.StorageKey ?? key);
            var sanitized = ParseSanitizedAdditionalData(module, key);
            if (dsItem == null)
            {
                ds.AddData(dsContext, dataManifest.ScopeType, dataManifest.StorageKey ?? key, sanitized);
            }
            else
            {
                ds.UpdateData(dsContext, dsItem, sanitized);
            }
            App.Services.CacheAdapter.SyncronizeCache(module);
        }

        private void SaveFilter()
        {
            ModuleController mc = new ModuleController();
            if (string.IsNullOrEmpty(txtSource.Text))
                mc.DeleteModuleSetting(ModuleId, "query");
            else
            {
                var module = OpenContentModuleConfig.Create(ModuleConfiguration, PortalSettings);
                var sanitized = ParseSanitizedQuerySettings(module);
                mc.UpdateModuleSetting(ModuleId, "query", sanitized.ToString(Formatting.None));
            }
        }

        private void SaveData()
        {
            var module = OpenContentModuleConfig.Create(this.ModuleConfiguration, PortalSettings);
            TemplateManifest template = module.Settings.Template;

            IDataSource ds = DataSourceManager.GetDataSource(module.Settings.Manifest.DataSource);
            var dsContext = OpenContentUtils.CreateDataContext(module);

            if (template != null && template.IsListTemplate)
            {
                string itemId = Request.QueryString["id"];
                if (!string.IsNullOrEmpty(itemId))
                {
                    var dsItem = ds.Get(dsContext, itemId);
                    if (string.IsNullOrEmpty(txtSource.Text))
                    {
                        if (dsItem != null)
                        {
                            ds.Delete(dsContext, dsItem);
                            App.Services.CacheAdapter.SyncronizeCache(module);
                        }
                    }
                    else
                    {
                        var json = ParseSanitizedDataItem(module);
                        if (dsItem == null)
                        {
                            ds.Add(dsContext, json);
                        }
                        else
                        {
                            ds.Update(dsContext, dsItem, json);
                        }
                        App.Services.CacheAdapter.SyncronizeCache(module);

                        ApplyModuleTitleFromJson(json);
                    }
                }
                else
                {
                    JArray lst = null;
                    if (!string.IsNullOrEmpty(txtSource.Text))
                    {
                        lst = JArray.Parse(txtSource.Text);
                    }
                    var dataList = ds.GetAll(dsContext, null).Items;
                    foreach (var item in dataList)
                    {
                        ds.Delete(dsContext, item);
                    }
                    if (lst != null)
                    {
                        foreach (var token in lst)
                        {
                            var jobj = token as JObject;
                            if (jobj == null)
                                throw new JsonReaderException("List items must be JSON objects.");
                            ds.Add(dsContext, SanitizeDataObject(module, jobj));
                        }
                    }
                }
            }
            else
            {
                dsContext.Single = true;
                var dsItem = ds.Get(dsContext, null);
                if (string.IsNullOrEmpty(txtSource.Text))
                {
                    if (dsItem != null)
                    {
                        ds.Delete(dsContext, dsItem);
                    }
                }
                else
                {
                    var json = ParseSanitizedDataItem(module);
                    if (dsItem == null)
                    {
                        ds.Add(dsContext, json);
                    }
                    else
                    {
                        ds.Update(dsContext, dsItem, json);
                    }
                    ApplyModuleTitleFromJson(json);
                }
            }
        }

        private void ApplyModuleTitleFromJson(JObject json)
        {
            if (json["ModuleTitle"] != null && json["ModuleTitle"].Type == JTokenType.String)
            {
                ModuleContext.Configuration.UpdateModuleTitle(json["ModuleTitle"].ToString());
            }
            else if (json["ModuleTitle"] != null && json["ModuleTitle"].Type == JTokenType.Object)
            {
                var cultureCode = DnnLanguageUtils.GetCurrentCultureCode();
                if (json["ModuleTitle"][cultureCode] != null)
                    ModuleContext.Configuration.UpdateModuleTitle(json["ModuleTitle"][cultureCode].ToString());
            }
        }

        private void SaveSettings()
        {
            ModuleController mc = new ModuleController();
            if (string.IsNullOrEmpty(txtSource.Text))
                mc.DeleteModuleSetting(ModuleId, "data");
            else
            {
                var module = OpenContentModuleConfig.Create(ModuleConfiguration, PortalSettings);
                var sanitized = ParseSanitizedModuleSettings(module);
                mc.UpdateModuleSetting(ModuleId, "data", sanitized.ToString(Formatting.None));
            }
        }

        private void SaveFormSettings()
        {
            ModuleController mc = new ModuleController();
            if (string.IsNullOrEmpty(txtSource.Text))
                mc.DeleteModuleSetting(ModuleId, "formsettings");
            else
            {
                var sanitized = ParseSanitizedFormSettings();
                mc.UpdateModuleSetting(ModuleId, "formsettings", sanitized.ToString(Formatting.None));
            }
        }
        protected void cmdCancel_Click(object sender, EventArgs e)
        {
            Response.Redirect(Globals.NavigateURL(), true);
        }
        private void sourceList_SelectedIndexChanged(object sender, EventArgs e)
        {
            phVersions.Visible = sourceList.SelectedValue == DATATYPE_DATA;
            DisplayFile(sourceList.SelectedValue);
        }
        #endregion
    }
}

