#region Copyright

// 
// Copyright (c) 2015-2017
// by Satrabel
// 

#endregion

#region Using Statements

using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Web.Http;
using DotNetNuke.Web.Api;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.IO;
using DotNetNuke.Security;
using Satrabel.OpenContent.Components.Json;
using DotNetNuke.Entities.Modules;
using System.Collections.Generic;
using System.Diagnostics;
using DotNetNuke.Services.Localization;
using Satrabel.OpenContent.Components.Alpaca;
using Satrabel.OpenContent.Components.Manifest;
using Satrabel.OpenContent.Components.Datasource;
using Satrabel.OpenContent.Components.Dnn;
using DotNetNuke.Services.FileSystem;
using Satrabel.OpenContent.Components.Common;

#endregion

namespace Satrabel.OpenContent.Components
{
    [SupportedModules("OpenContent")]
    public class OpenContentAPIController : DnnApiController
    {
        #region Queries

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.View)]
        [HttpGet]
        public HttpResponseMessage Edit()
        {
            return Edit(null);
        }

        /// <summary>
        /// Edits the specified identifier.
        /// </summary>
        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.View)]
        [HttpGet]
        public HttpResponseMessage Edit(string id)
        {
            try
            {
                var module = OpenContentModuleConfig.Create(ActiveModule, PortalSettings);
                IDataSource ds = DataSourceManager.GetDataSource(module.Settings.Manifest.DataSource);
                var dsContext = OpenContentUtils.CreateDataContext(module);
                IDataItem dsItem = null;
                if (module.IsListMode())
                {
                    if (!string.IsNullOrEmpty(id)) // not a new item
                    {
                        dsItem = ds.Get(dsContext, id);
                    }
                }
                else
                {
                    dsContext.Single = true;
                    dsItem = ds.Get(dsContext, null);
                }
                int createdByUserid = -1;
                var json = ds.GetAlpaca(dsContext, true, true, true);
                if (ds is IDataActions)
                {
                    var actions = ((IDataActions)ds).GetActions(dsContext, dsItem);
                    if (json["options"] == null) json["options"] = new JObject();
                    if (json["options"]["form"] == null) json["options"]["form"] = new JObject();
                    if (json["options"]["form"]["buttons"] == null) json["options"]["form"]["buttons"] = new JObject();
                    var buttons = json["options"]["form"]["buttons"] as JObject;
                    var newButtons = new JObject();
                    foreach (var act in actions)
                    {
                        var but = buttons[act.Name];
                        if (but == null)
                        {
                            but = new JObject();
                        }
                        but["after"] = act.AfterExecute;
                        newButtons[act.Name] = but;

                    }
                    json["options"]["form"]["buttons"] = newButtons;
                }
                string itemKey;
                if (dsItem == null)
                {
                    itemKey = ObjectId.NewObjectId().ToString();
                }
                else
                {
                    itemKey = dsItem.Key;
                    json["data"] = dsItem.Data;
                    if (json["schema"]["properties"]["ModuleTitle"] is JObject)
                    {
                        if (json["data"]["ModuleTitle"] != null && json["data"]["ModuleTitle"].Type == JTokenType.String)
                        {
                            json["data"]["ModuleTitle"] = ActiveModule.ModuleTitle;
                        }
                        else if (json["data"]["ModuleTitle"] != null && json["data"]["ModuleTitle"].Type == JTokenType.Object)
                        {
                            json["data"]["ModuleTitle"][DnnLanguageUtils.GetCurrentCultureCode()] = ActiveModule.ModuleTitle;
                        }
                    }
                    var versions = ds.GetVersions(dsContext, dsItem);
                    if (versions != null)
                    {
                        json["versions"] = versions;
                    }
                    createdByUserid = dsItem.CreatedByUserId;
                }

                var context = new JObject();
                var currentLocale = DnnLanguageUtils.GetCurrentLocale(PortalSettings.PortalId);
                context["culture"] = currentLocale.Code;  //todo why not use  DnnLanguageUtils.GetCurrentCultureCode() ???
                context["defaultCulture"] = LocaleController.Instance.GetDefaultLocale(PortalSettings.PortalId).Code;
                context["numberDecimalSeparator"] = currentLocale.Culture.NumberFormat.NumberDecimalSeparator;
                context["rootUrl"] = System.Web.VirtualPathUtility.ToAbsolute(string.Concat(System.Web.HttpRuntime.AppDomainAppVirtualPath, "/"));
                context["alpacaCulture"] = AlpacaEngine.AlpacaCulture(currentLocale.Code);
                context["bootstrap"] = App.Services.CreateGlobalSettingsRepository(PortalSettings.PortalId).GetEditLayout() != AlpacaLayoutEnum.DNN;
                context["horizontal"] = App.Services.CreateGlobalSettingsRepository(PortalSettings.PortalId).GetEditLayout() == AlpacaLayoutEnum.BootstrapHorizontal;
                context["itemKey"] = itemKey;
                json["context"] = context;

                var manifest = module.Settings.Manifest;
                //todo: can't we do some of these checks at the beginning of this method to fail faster?
                bool isCreate = dsItem == null;
                if (!DnnPermissionsUtils.HasEditPermissions(module, manifest.GetEditRole(), manifest.GetEditRoleAllItems(), createdByUserid, isCreate))
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized);
                }

                return Request.CreateResponse(HttpStatusCode.OK, json);
            }
            catch (Exception exc)
            {
                App.Services.Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.View)]
        [HttpGet]
        public HttpResponseMessage EditData(string key)
        {
            try
            {
                var module = OpenContentModuleConfig.Create(ActiveModule, PortalSettings);
                var dataManifest = module.Settings.Manifest.GetAdditionalData(key);

                var manifest = module.Settings.Manifest;
                //todo: can't we do some of these checks at the beginning of this method to fail faster?
                if (!DnnPermissionsUtils.HasModuleWideEditPermissions(module, manifest.GetEditRole(), manifest.GetEditRoleAllItems()))
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized);
                }

                IDataSource ds = DataSourceManager.GetDataSource(module.Settings.Manifest.DataSource);
                var dsContext = OpenContentUtils.CreateDataContext(module, UserInfo.UserID);

                var dsItem = ds.GetData(dsContext, dataManifest.ScopeType, dataManifest.StorageKey ?? key);
                var json = ds.GetDataAlpaca(dsContext, true, true, true, key);
                if (dsItem != null)
                {
                    json["data"] = dsItem.Data;
                    var versions = ds.GetDataVersions(dsContext, dsItem);
                    if (versions != null)
                    {
                        json["versions"] = versions;
                    }
                }
                return Request.CreateResponse(HttpStatusCode.OK, json);
            }
            catch (Exception exc)
            {
                App.Services.Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.View)]
        [ValidateAntiForgeryToken]
        [HttpPost]
        public HttpResponseMessage UpdateData(JObject json)
        {
            try
            {
                var module = OpenContentModuleConfig.Create(ActiveModule, PortalSettings);

                var manifest = module.Settings.Manifest;
                //todo: can't we do some of these checks at the beginning of this method to fail faster?
                if (!DnnPermissionsUtils.HasModuleWideEditPermissions(module, manifest.GetEditRole(), manifest.GetEditRoleAllItems()))
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized);
                }

                string key = json["key"].ToString();
                var dataManifest = module.Settings.Template.Manifest.GetAdditionalData(key);

                IDataSource ds = DataSourceManager.GetDataSource(module.Settings.Manifest.DataSource);
                var dsContext = OpenContentUtils.CreateDataContext(module, UserInfo.UserID);

                var dsItem = ds.GetData(dsContext, dataManifest.ScopeType, dataManifest.StorageKey ?? key);
                var formData = json["form"] as JObject;
                if (formData == null)
                    return Request.CreateErrorResponse(HttpStatusCode.BadRequest, "Invalid form data.");

                var alpaca = ds.GetDataAlpaca(dsContext, true, true, false, key);
                formData = (JObject)formData.DeepClone();
                AlpacaDataSanitizer.Sanitize(formData, alpaca["schema"], alpaca["options"]);

                if (dsItem == null)
                {
                    ds.AddData(dsContext, dataManifest.ScopeType, dataManifest.StorageKey ?? key, formData);
                }
                else
                {
                    ds.UpdateData(dsContext, dsItem, formData);
                }
                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    isValid = true
                });
            }
            catch (DataNotValidException ex)
            {
                return ValidationFailure(ex);
            }
            catch (Exception exc)
            {
                App.Services.Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.View)]
        [HttpGet]
        public HttpResponseMessage Version(string id, string ticks)
        {
            var module = OpenContentModuleConfig.Create(ActiveModule, PortalSettings);
            JToken json = new JObject();
            try
            {
                int createdByUserid = -1;

                IDataSource ds = DataSourceManager.GetDataSource(module.Settings.Manifest.DataSource);
                var dsContext = OpenContentUtils.CreateDataContext(module, UserInfo.UserID);

                var dsItem = ds.Get(dsContext, id);
                if (dsItem != null)
                {
                    var version = ds.GetVersion(dsContext, dsItem, new DateTime(long.Parse(ticks)));
                    if (version != null)
                    {
                        json = version;
                        createdByUserid = dsItem.CreatedByUserId;
                    }
                }



                var manifest = module.Settings.Template.Manifest;
                //todo: can't we do some of these checks at the beginning of this method to fail faster?
                if (!DnnPermissionsUtils.HasEditPermissions(module, manifest.GetEditRole(), manifest.GetEditRoleAllItems(), createdByUserid))
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized);
                }
                return Request.CreateResponse(HttpStatusCode.OK, json);
            }
            catch (Exception exc)
            {
                App.Services.Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.Admin)]
        [HttpGet]
        public HttpResponseMessage Settings()
        {
            string data = (string)ActiveModule.ModuleSettings["data"];
            string template = (string)ActiveModule.ModuleSettings["template"];
            try
            {
                var templateUri = new FileUri(template);
                string key = templateUri.FileNameWithoutExtension;
                var fb = new FormBuilder(templateUri);
                JObject json = fb.BuildForm(key, DnnLanguageUtils.GetCurrentCultureCode());

                var dataJson = data.ToJObject("Raw settings json");
                if (dataJson != null)
                    json["data"] = dataJson;

                if (json["data"] == null || json["data"].Type != JTokenType.Object)
                {
                    json["data"] = new JObject();
                }

                if (json["schema"]["properties"]["ModuleTitle"] is JObject)
                {
                    if (json["data"]["ModuleTitle"] != null && json["data"]["ModuleTitle"].Type == JTokenType.String)
                    {
                        json["data"]["ModuleTitle"] = ActiveModule.ModuleTitle;
                    }
                    else if (json["data"]["ModuleTitle"] != null && json["data"]["ModuleTitle"].Type == JTokenType.Object)
                    {
                        json["data"]["ModuleTitle"][DnnLanguageUtils.GetCurrentCultureCode()] = ActiveModule.ModuleTitle;
                    }
                    else
                    {
                        json["data"]["ModuleTitle"] = ActiveModule.ModuleTitle;
                    }
                }
                return Request.CreateResponse(HttpStatusCode.OK, json);
            }
            catch (Exception exc)
            {
                App.Services.Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.Admin)]
        [HttpGet]
        public HttpResponseMessage EditSettings(string key)
        {
            return EditSettings(key, true);
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.Admin)]
        [HttpGet]
        public HttpResponseMessage EditSettings(string key, bool templateFolder)
        {
            string data = (string)ActiveModule.ModuleSettings[key];
            try
            {
                OpenContentSettings settings = ActiveModule.OpenContentSettings();
                var fb = new FormBuilder(templateFolder ? settings.TemplateDir : new FolderUri("~/DesktopModules/OpenContent"));
                JObject json = fb.BuildForm(key, DnnLanguageUtils.GetCurrentCultureCode());
                var dataJson = data.ToJObject("Raw settings json");
                if (dataJson != null) 
                    json["data"] = dataJson;
                else
                    json["data"] = new JObject();

                if (json["schema"]["properties"]["ModuleTitle"] is JObject)
                {
                    if (json["data"]["ModuleTitle"] != null && json["data"]["ModuleTitle"].Type == JTokenType.String)
                    {
                        json["data"]["ModuleTitle"] = ActiveModule.ModuleTitle;
                    }
                    else if (json["data"]["ModuleTitle"] != null && json["data"]["ModuleTitle"].Type == JTokenType.Object)
                    {
                        json["data"]["ModuleTitle"][DnnLanguageUtils.GetCurrentCultureCode()] = ActiveModule.ModuleTitle;
                    }
                    else
                    {
                        json["data"]["ModuleTitle"] = ActiveModule.ModuleTitle;
                    }
                }
                return Request.CreateResponse(HttpStatusCode.OK, json);
            }
            catch (Exception exc)
            {
                App.Services.Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.Admin)]
        [HttpGet]
        public HttpResponseMessage EditQuerySettings()
        {
            string data = (string)ActiveModule.ModuleSettings["query"];
            try
            {
                OpenContentSettings settings = ActiveModule.OpenContentSettings();
                var fb = new FormBuilder(settings.TemplateDir);
                JObject json = fb.BuildQuerySettings(settings.Template.Collection);
                var dataJson = data.ToJObject("query settings json");
                if (dataJson != null)
                    json["data"] = dataJson;

                return Request.CreateResponse(HttpStatusCode.OK, json);
            }
            catch (Exception exc)
            {
                App.Services.Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        /// <summary>
        /// Lookups the data for Additional Data.
        /// </summary>
        /// <param name="req">The req.</param>
        /// <returns></returns>
        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.View)]
        [HttpPost]
        public HttpResponseMessage LookupData(LookupDataRequestDTO req)
        {
            List<LookupResultDTO> res = new List<LookupResultDTO>();
            try
            {
                var module = OpenContentModuleConfig.Create(ActiveModule, PortalSettings);


                string key = req.dataKey;
                var additionalDataManifest = module.Settings.Template.Manifest.GetAdditionalData(key);

                IDataSource ds = DataSourceManager.GetDataSource(module.Settings.Manifest.DataSource);
                var dsContext = OpenContentUtils.CreateDataContext(module, UserInfo.UserID);

                var dataItems = ds.GetData(dsContext, additionalDataManifest.ScopeType, additionalDataManifest.StorageKey ?? key);
                if (dataItems != null)
                {
                    JToken json = dataItems.Data;
                    if (!string.IsNullOrEmpty(req.dataMember))
                    {
                        json = json[req.dataMember];
                    }
                    if (json is JArray)
                    {
                        json = json.DeepClone();
                        JsonUtils.SimplifyJson(json, DnnLanguageUtils.GetCurrentCultureCode());
                        AddLookupItems(req.valueField, req.textField, req.childrenField, res, json as JArray);

                    }
                }
                return Request.CreateResponse(HttpStatusCode.OK, res);
            }
            catch (Exception exc)
            {
                App.Services.Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.View)]
        [HttpPost]
        public HttpResponseMessage Lookup(LookupRequestDTO req)
        {
            int moduleid = req.moduleid > 0 ? req.moduleid : ActiveModule.ModuleID;
            int tabid = req.tabid > 0 ? req.tabid : ActiveModule.TabID;
            var module = OpenContentModuleConfig.Create(moduleid, tabid, PortalSettings);
            if (module == null) throw new Exception($"Can not find ModuleInfo (tabid:{req.tabid}, moduleid:{req.moduleid})");
            var manifest = module.Settings.Template.Manifest;
            if (!DnnPermissionsUtils.HasModuleWideEditPermissions(module, manifest.GetEditRole(), manifest.GetEditRoleAllItems()))
            {
                return Request.CreateResponse(HttpStatusCode.Unauthorized);
            }

            List<LookupResultDTO> res = new List<LookupResultDTO>();
            try
            {
                IDataSource ds = DataSourceManager.GetDataSource(module.Settings.Manifest.DataSource);
                var dsContext = OpenContentUtils.CreateDataContext(module, UserInfo.UserID);

                if (module.IsListMode())
                {
                    var items = ds.GetAll(dsContext, null).Items;
                    if (items != null)
                    {
                        foreach (var item in items)
                        {
                            var json = item.Data;

                            if (!string.IsNullOrEmpty(req.dataMember) && json[req.dataMember] != null)
                            {
                                json = json[req.dataMember];
                            }
                            json = json.DeepClone();
                            JsonUtils.SimplifyJson(json, DnnLanguageUtils.GetCurrentCultureCode());

                            var array = json as JArray;
                            if (array != null)
                            {
                                res.AddRange(array.Select(childItem =>
                                    new LookupResultDTO
                                    {
                                        value = string.IsNullOrEmpty(req.valueField) || childItem[req.valueField] == null ? "" : childItem[req.valueField].ToString(),
                                        text = string.IsNullOrEmpty(req.textField) || childItem[req.textField] == null ? "" : childItem[req.textField].ToString()
                                    }
                                    )
                                );
                            }
                            else
                            {
                                res.Add(new LookupResultDTO
                                {
                                    value = string.IsNullOrEmpty(req.valueField) || json[req.valueField] == null ? item.Id : json[req.valueField].ToString(),
                                    text = string.IsNullOrEmpty(req.textField) || json[req.textField] == null ? item.Title : json[req.textField].ToString()
                                });
                            }
                        }
                    }
                }
                else
                {
                    dsContext.Single = true;
                    var struc = ds.Get(dsContext, null);
                    if (struc != null)
                    {
                        JToken json = struc.Data;
                        if (!string.IsNullOrEmpty(req.dataMember))
                        {
                            json = json[req.dataMember];
                            json = json.DeepClone();
                            JsonUtils.SimplifyJson(json, DnnLanguageUtils.GetCurrentCultureCode());

                            if (json is JArray)
                            {
                                foreach (JToken item in (JArray)json)
                                {
                                    res.Add(new LookupResultDTO()
                                    {
                                        value = item[req.valueField] == null ? "" : item[req.valueField].ToString(),
                                        text = item[req.textField] == null ? "" : item[req.textField].ToString()
                                    });
                                }
                            }
                        }
                    }
                }
                return Request.CreateResponse(HttpStatusCode.OK, res);
            }
            catch (Exception exc)
            {
                App.Services.Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.Edit)]
        [HttpPost]
        public HttpResponseMessage LookupCollection(LookupCollectionRequestDTO req)
        {
            var module = OpenContentModuleConfig.Create(ActiveModule, PortalSettings);
            var res = new List<LookupResultDTO>();
            string collection;
            string collectionError;
            if (!OpenContentCollectionAccess.TryValidateContentCollection(module, req.collection, out collection, out collectionError))
            {
                return Request.CreateResponse(HttpStatusCode.NotFound);
            }
            if (!OpenContentCollectionAccess.HasCollectionEditAccess(module, collection, -1))
            {
                return Request.CreateResponse(HttpStatusCode.Unauthorized);
            }

            try
            {
                IDataSource ds = DataSourceManager.GetDataSource(module.Settings.Manifest.DataSource);
                var dsContext = OpenContentUtils.CreateDataContext(module, UserInfo.UserID);
                dsContext.Collection = collection;

                if (module.IsListMode())
                {
                    var items = ds.GetAll(dsContext, null).Items;
                    if (items != null)
                    {
                        foreach (var item in items)
                        {
                            var json = item.Data as JObject;
                            json = json.DeepClone() as JObject;
                            JsonUtils.SimplifyJson(json, DnnLanguageUtils.GetCurrentCultureCode());
                            if (json?[req.textField] != null)
                            {
                                res.Add(new LookupResultDTO()
                                {
                                    value = item.Id,
                                    text = json[req.textField].ToString()
                                });
                            }
                        }
                    }
                }
                return Request.CreateResponse(HttpStatusCode.OK, res);
            }
            catch (Exception exc)
            {
                App.Services.Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        private static void AddLookupItems(string valueField, string textField, string childrenField, List<LookupResultDTO> res, JArray json, string prefix = "")
        {
            foreach (JToken item in json)
            {
                res.Add(new LookupResultDTO()
                {
                    value = item[valueField] == null ? "" : item[valueField].ToString(),
                    text = item[textField] == null ? "" : prefix + item[textField].ToString()
                });

                if (!string.IsNullOrEmpty(childrenField) && item[childrenField] is JArray)
                {
                    var childJson = item[childrenField] as JArray;
                    AddLookupItems(valueField, textField, childrenField, res, childJson, $"{prefix}..");
                }
            }
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.Admin)]
        [HttpGet]
        public HttpResponseMessage LoadBuilder(string key)
        {
            if (!IsValidBuilderKey(key))
                return Request.CreateErrorResponse(HttpStatusCode.BadRequest, "Invalid builder key.");


            try
            {
                var templateDir = ActiveModule.OpenContentSettings().TemplateDir;
                var templatePath = Path.GetFullPath(templateDir.PhysicalFullDirectory);
                string prefix = string.IsNullOrEmpty(key) ? "" : key + "-";
                var builderFile = new FileUri(templateDir, $"{prefix}builder.json");
                var schemaFile = new FileUri(templateDir, $"{prefix}schema.json");
                var optionsFile = new FileUri(templateDir, $"{prefix}options.json");
                if (ResolveBuilderFilePath(builderFile, templatePath) == null ||
                    ResolveBuilderFilePath(schemaFile, templatePath) == null ||
                    ResolveBuilderFilePath(optionsFile, templatePath) == null)
                    return Request.CreateErrorResponse(HttpStatusCode.BadRequest, "Invalid builder file path.");



                OpenContentSettings settings = ActiveModule.OpenContentSettings();
                
                JObject json = new JObject();
                var dataJson = JsonUtils.LoadJsonFromCacheOrDisk(new FileUri(settings.TemplateDir, $"{prefix}builder.json"));
                if (dataJson != null)
                    json["data"] = dataJson;

                var schemaJson = JsonUtils.LoadJsonFromCacheOrDisk(new FileUri(settings.TemplateDir, $"{prefix}schema.json"));
                if (schemaJson != null)
                    json["schema"] = schemaJson;

                var optionsJson = JsonUtils.LoadJsonFromCacheOrDisk(new FileUri(settings.TemplateDir, $"{prefix}options.json"));
                if (optionsJson != null)
                    json["options"] = optionsJson;

                return Request.CreateResponse(HttpStatusCode.OK, json);
            }
            catch (Exception exc)
            {
                App.Services.Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        #endregion

        #region Commands

        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.View)]
        [ValidateAntiForgeryToken]
        [HttpPost]
        public HttpResponseMessage Update(JObject json)
        {
            try
            {
                var module = OpenContentModuleConfig.Create(ActiveModule, PortalSettings);
                var manifest = module.Settings.Template.Manifest;
                int createdByUserid = -1;

                IDataSource ds = DataSourceManager.GetDataSource(module.Settings.Manifest.DataSource);
                var dsContext = OpenContentUtils.CreateDataContext(module, UserInfo.UserID);

                IDataItem dsItem = null;
                if (module.IsListMode())
                {
                    if (json["id"] != null)
                    {
                        var itemId = json["id"].ToString();
                        dsItem = ds.Get(dsContext, itemId);
                        if (dsItem != null)
                            createdByUserid = dsItem.CreatedByUserId;
                    }
                }
                else
                {
                    dsContext.Single = true;
                    dsItem = ds.Get(dsContext, null);
                    if (dsItem != null)
                        createdByUserid = dsItem.CreatedByUserId;
                }

                //todo: can't we do some of these checks at the beginning of this method to fail faster?
                bool isCreate = dsItem == null;
                if (!DnnPermissionsUtils.HasEditPermissions(module, manifest.GetEditRole(), manifest.GetEditRoleAllItems(), createdByUserid, isCreate))
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized);
                }

                var formData = json["form"] as JObject;
                if (formData == null)
                    return Request.CreateErrorResponse(HttpStatusCode.BadRequest, "Invalid form data.");

                var alpaca = ds.GetAlpaca(dsContext, true, true, false);
                formData = (JObject)formData.DeepClone();
                AlpacaDataSanitizer.Sanitize(formData, alpaca["schema"], alpaca["options"]);

                AddNotifyInfo(dsContext);
                try
                {
                    if (dsItem == null)
                    {
                        ds.Add(dsContext, formData);
                    }
                    else
                    {
                        ds.Update(dsContext, dsItem, formData);
                    }
                    App.Services.CacheAdapter.SyncronizeCache(module);
                }
                catch (DataNotValidException ex)
                {
                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        isValid = false,
                        validMessage = ex.Message
                    });
                }

                if (formData["ModuleTitle"] != null && formData["ModuleTitle"].Type == JTokenType.String)
                {
                    ActiveModule.UpdateModuleTitle(formData["ModuleTitle"].ToString());
                }
                else if (formData["ModuleTitle"] != null && formData["ModuleTitle"].Type == JTokenType.Object)
                {
                    var cultureCode = DnnLanguageUtils.GetCurrentCultureCode();
                    if (formData["ModuleTitle"][cultureCode] != null)
                    {
                        ActiveModule.UpdateModuleTitle(formData["ModuleTitle"][cultureCode].ToString());
                    }
                }
                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    isValid = true
                });
            }
            catch (DataNotValidException ex)
            {
                return ValidationFailure(ex);
            }
            catch (Exception exc)
            {
                App.Services.Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }


        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.View)]
        [ValidateAntiForgeryToken]
        [HttpPost]
        public HttpResponseMessage ReOrder(List<string> ids)
        {
            try
            {
                var module = OpenContentModuleConfig.Create(ActiveModule, PortalSettings);
                var manifest = module.Settings.Manifest;
                var editRole = manifest.GetEditRole();
                var editRoleAllItems = manifest.GetEditRoleAllItems();

                IDataSource ds = DataSourceManager.GetDataSource(module.Settings.Manifest.DataSource);
                var dsContext = OpenContentUtils.CreateDataContext(module, UserInfo.UserID);

                var alpaca = ds.GetAlpaca(dsContext, false, true, false);
                var opt = alpaca["options"]?["fields"]?["SortIndex"]?["type"]?.ToString();
                var ml = opt == "mlnumber";

                if (!module.IsListMode())
                    return Request.CreateResponse(HttpStatusCode.OK, new { isValid = true });

                if (ids == null)
                    return Request.CreateResponse(HttpStatusCode.OK, new { isValid = true });

                foreach (var id in ids)
                {
                    if (id == "-1") continue;
                    var dsItem = ds.Get(dsContext, id);
                    if (dsItem == null)
                        return Request.CreateResponse(HttpStatusCode.Unauthorized);
                    if (!DnnPermissionsUtils.HasEditPermissions(module, editRole, editRoleAllItems, dsItem.CreatedByUserId))
                        return Request.CreateResponse(HttpStatusCode.Unauthorized);
                }

                int i = 1;
                string errorOccured = "";
                foreach (var id in ids)
                {
                    if (id == "-1") continue; // ignore items explicitly marked with id -1;
                    var dsItem = ds.Get(dsContext, id);
                    if (dsItem == null)
                    {
                        Utils.DebuggerBreak(); // item not found. investigate!
                        errorOccured = $"Reorder failed. Unknown item {id}. Reindex module and try again.";
                        App.Services.Logger.Error(errorOccured);
                        continue;
                    }
                    var json = dsItem.Data;

                    if (ml) // multi language
                    {
                        #region Normalize irregulatities with SortIndex field
                        // if old data-format (single-language) detected. Migrate to ML version.
                        if (json["SortIndex"] == null || json["SortIndex"].Type != JTokenType.Object)
                        {
                            json["SortIndex"] = new JObject();
                        }

                        // if not all site languages initialized, then give them a default value.
                        var langList = DnnLanguageUtils.GetPortalLocales(this.PortalSettings.PortalId);
                        if (json["SortIndex"].Count() != langList.Count)
                        {
                            foreach (var locale in langList)
                            {
                                json["SortIndex"][locale.Key] = i;
                            }
                        }
                        #endregion

                        // Set the new SortIndex value for this item.
                        var sortIndex = json["SortIndex"][DnnLanguageUtils.GetCurrentCultureCode()].Value<int>();
                        if (sortIndex != i)
                        {
                            json["SortIndex"][DnnLanguageUtils.GetCurrentCultureCode()] = i;
                            ds.Update(dsContext, dsItem, json);
                        }
                    }
                    else
                    {
                        var sortIndex = json["SortIndex"] == null ? -1 : json["SortIndex"].Value<int>();
                        if (sortIndex != i)
                        {
                            json["SortIndex"] = i;
                            ds.Update(dsContext, dsItem, json);
                        }
                    }
                    i++;
                }
                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    isValid = string.IsNullOrEmpty(errorOccured),
                    errorMsg = errorOccured
                });
            }
            catch (Exception exc)
            {
                App.Services.Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        private void AddNotifyInfo(DataSourceContext dsContext)
        {
            string jsonSettings = ActiveModule.ModuleSettings["notifications"] as string;
            if (!string.IsNullOrEmpty(jsonSettings))
            {
                dsContext.Options = new JObject();
                dsContext.Options = JObject.Parse(jsonSettings);
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.View)]
        public HttpResponseMessage Action(SubmitDTO req)
        {
            try
            {
                var module = OpenContentModuleConfig.Create(ActiveModule, PortalSettings);
                var manifest = module.Settings.Template.Manifest;
                int createdByUserid = -1;

                IDataSource ds = DataSourceManager.GetDataSource(module.Settings.Manifest.DataSource);
                var dsContext = OpenContentUtils.CreateDataContext(module, UserInfo.UserID);

                IDataItem dsItem = null;
                if (module.IsListMode())
                {
                    if (req.id != null)
                    {
                        var itemId = req.id;
                        dsItem = ds.Get(dsContext, itemId);
                        if (dsItem != null)
                            createdByUserid = dsItem.CreatedByUserId;
                    }
                }
                else
                {
                    dsContext.Single = true;
                    dsItem = ds.Get(dsContext, null);
                    if (dsItem != null)
                        createdByUserid = dsItem.CreatedByUserId;
                }

                //todo: can't we do some of these checks at the beginning of this method to fail faster?
                bool isCreate = dsItem == null;
                if (!DnnPermissionsUtils.HasEditPermissions(module, manifest.GetEditRole(), manifest.GetEditRoleAllItems(), createdByUserid, isCreate))
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized);
                }
                if (string.Equals(req.action, "FormSubmit", StringComparison.OrdinalIgnoreCase))
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized);
                }
                if (!OpenContentWriteUtils.IsAllowedDataSourceAction(ds, dsContext, dsItem, req.action))
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized);
                }
                if (req.form != null)
                {
                    req.form = OpenContentWriteUtils.SanitizeItemData(ds, dsContext, req.form);
                }
                try
                {
                    var res = ds.Action(dsContext, req.action, dsItem, req.form);
                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        isValid = true,
                        result = res
                    });
                }
                catch (DataNotValidException ex)
                {
                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        isValid = false,
                        validMessage = ex.Message
                    });
                }
            }
            catch (DataNotValidException ex)
            {
                return ValidationFailure(ex);
            }
            catch (Exception exc)
            {
                App.Services.Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.View)]
        [ValidateAntiForgeryToken]
        [HttpPost]
        public HttpResponseMessage Delete(JObject json)
        {
            try
            {
                var module = OpenContentModuleConfig.Create(ActiveModule, PortalSettings);
                var manifest = module.Settings.Template.Manifest;
                int createdByUserid = -1;

                IDataSource ds = DataSourceManager.GetDataSource(module.Settings.Manifest.DataSource);
                var dsContext = OpenContentUtils.CreateDataContext(module, UserInfo.UserID);

                IDataItem content = null;
                if (module.IsListMode())
                {
                    content = ds.Get(dsContext, json["id"].ToString());
                    if (content != null)
                    {
                        createdByUserid = content.CreatedByUserId;
                    }
                }
                else
                {
                    dsContext.Single = true;
                    content = ds.Get(dsContext, null);
                    if (content != null)
                    {
                        createdByUserid = content.CreatedByUserId;
                    }
                }

                //todo: can't we do some of these checks at the beginning of this method to fail faster?
                if (!DnnPermissionsUtils.HasEditPermissions(module, manifest.GetEditRole(), manifest.GetEditRoleAllItems(), createdByUserid))
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized);
                }
                AddNotifyInfo(dsContext);
                if (content != null)
                {
                    ds.Delete(dsContext, content);
                }
                App.Services.CacheAdapter.SyncronizeCache(module);

                if (module.IsListMode() && module.Settings.Manifest.DeleteFiles && content != null)
                {
                    var folderManager = FolderManager.Instance;
                    var fileManager = FileManager.Instance;

                    var uploadfolder = "OpenContent/Files/" + ActiveModule.ModuleID + "/" + content.Key;
                    var moduleFolder = folderManager.GetFolder(PortalSettings.PortalId, uploadfolder);
                    if (moduleFolder != null)
                    {
                        var files = folderManager.GetFiles(moduleFolder);
                        fileManager.DeleteFiles(files);
                        folderManager.DeleteFolder(moduleFolder);
                    }

                    uploadfolder = "OpenContent/Cropped/" + ActiveModule.ModuleID + "/" + content.Key;
                    moduleFolder = folderManager.GetFolder(PortalSettings.PortalId, uploadfolder);
                    if (moduleFolder != null)
                    {
                        var files = folderManager.GetFiles(moduleFolder);
                        fileManager.DeleteFiles(files);
                        folderManager.DeleteFolder(moduleFolder);
                    }
                }

                return Request.CreateResponse(HttpStatusCode.OK, "");
            }
            catch (Exception exc)
            {
                App.Services.Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.Admin)]
        [ValidateAntiForgeryToken]
        [HttpPost]
        public HttpResponseMessage UpdateSettings(JObject json)
        {
        if (!(UserInfo?.UserID > 0))
                return Request.CreateResponse(HttpStatusCode.Unauthorized);

            try
            {
                var mc = new ModuleController();
                int moduleId = ActiveModule.ModuleID;
                if (json["data"] != null)
                {
                    var dataObject = json["data"] as JObject;
                    if (dataObject == null)
                        return Request.CreateErrorResponse(HttpStatusCode.BadRequest, "Invalid settings data.");

                    dataObject = (JObject)dataObject.DeepClone();
                    string template = (string)ActiveModule.ModuleSettings["template"];
                    var templateUri = new FileUri(template);
                    string formKey = templateUri.FileNameWithoutExtension;
                    var culture = DnnLanguageUtils.GetCurrentCultureCode();
                    var formDef = new FormBuilder(templateUri).BuildForm(formKey, culture);
                    AlpacaDataSanitizer.Sanitize(dataObject, formDef["schema"], formDef["options"]);

                    mc.UpdateModuleSetting(moduleId, "data", dataObject.ToString(Formatting.None));

                    if (dataObject["ModuleTitle"] != null && dataObject["ModuleTitle"].Type == JTokenType.String)
                    {
                        ActiveModule.UpdateModuleTitle(dataObject["ModuleTitle"].ToString());
                    }
                    else if (dataObject["ModuleTitle"] != null && dataObject["ModuleTitle"].Type == JTokenType.Object)
                    {
                        var cultureCode = DnnLanguageUtils.GetCurrentCultureCode();
                        if (dataObject["ModuleTitle"][cultureCode] != null)
                        {
                            ActiveModule.UpdateModuleTitle(dataObject["ModuleTitle"][cultureCode].ToString());
                        }
                    }

                }
                else if (json["form"] != null)
                {
                    var keyToken = json["key"];
                    var key = keyToken?.Type == JTokenType.String ? (string)keyToken : null;
                    if (key != "formsettings" && key != "notifications")
                        return Request.CreateErrorResponse(HttpStatusCode.BadRequest, "Invalid form settings key.");

                    JObject formData;
                    try
                    {
                        formData = json["form"] as JObject ?? JObject.Parse(json["form"].ToString());
                    }
                    catch (JsonReaderException)
                    {
                        return Request.CreateErrorResponse(HttpStatusCode.BadRequest, "Invalid form data.");
                    }

                    formData = (JObject)formData.DeepClone();
                    var folder = new FolderUri("~/DesktopModules/OpenContent");
                    var culture = DnnLanguageUtils.GetCurrentCultureCode();
                    var formDef = new FormBuilder(folder).BuildForm(key, culture);
                    AlpacaDataSanitizer.Sanitize(formData, formDef["schema"], formDef["options"]);
                    mc.UpdateModuleSetting(moduleId, key, formData.ToString(Formatting.None));
                }
                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    isValid = true
                });
            }
            catch (DataNotValidException ex)
            {
                return ValidationFailure(ex);
            }
            catch (Exception exc)
            {
                App.Services.Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.Admin)]
        [ValidateAntiForgeryToken]
        [HttpPost]
        public HttpResponseMessage UpdateQuerySettings(JObject json)
        {
            if (!(UserInfo?.UserID > 0))
                return Request.CreateResponse(HttpStatusCode.Unauthorized);

            try
            {
                var mc = new ModuleController();
                int moduleId = ActiveModule.ModuleID;
                if (json["form"] != null)
                {
                    JObject formData;
                    try
                    {
                        formData = json["form"] as JObject ?? JObject.Parse(json["form"].ToString());
                    }
                    catch (JsonReaderException)
                    {
                        return Request.CreateErrorResponse(HttpStatusCode.BadRequest, "Invalid form data.");
                    }

                    var settings = ActiveModule.OpenContentSettings();
                    var formDef = new FormBuilder(settings.TemplateDir).BuildQuerySettings(settings.Template.Collection);
                    formData = OpenContentWriteUtils.SanitizeWithDefinition(formData, formDef);
                    mc.UpdateModuleSetting(moduleId, "query", formData.ToString(Formatting.None));
                }
                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    isValid = true
                });
            }
            catch (DataNotValidException ex)
            {
                return ValidationFailure(ex);
            }
            catch (Exception exc)
            {
                App.Services.Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.Admin)]
        [ValidateAntiForgeryToken]
        [HttpPost]
        public HttpResponseMessage UpdateBuilder(JObject json)
        {
            if (!(UserInfo?.UserID > 0))
                return Request.CreateResponse(HttpStatusCode.Unauthorized);

            var keyToken = json?["key"];
            if (keyToken?.Type != JTokenType.String || !IsValidBuilderKey((string)keyToken))
                return Request.CreateErrorResponse(HttpStatusCode.BadRequest, "Invalid builder key.");


            bool builderV2 = App.Services.CreateGlobalSettingsRepository(ActiveModule.PortalID).IsBuilderV2();
            try
            {
                OpenContentSettings settings = ActiveModule.OpenContentSettings();

                if (settings.Manifest.BuilderVersion > 0)
                {
                    builderV2 = settings.Manifest.BuilderVersion == 2;
                }

                if (json["data"] != null && json["schema"] != null && json["options"] != null)
                {
                    var key = json["key"].ToString();
                    string prefix = string.IsNullOrEmpty(key) ? "" : key + "-";
                    var schema = json["schema"].ToString();
                    var options = json["options"].ToString();
                    var view = json["view"].ToString();
                    var index = json["index"].ToString();
                    var data = json["data"].ToString();
                    var builderfile = new FileUri(settings.TemplateDir, $"{prefix}builder.json");
                    var schemafile = new FileUri(settings.TemplateDir, $"{prefix}schema.json");
                    var optionsfile = new FileUri(settings.TemplateDir, $"{prefix}options.json");
                    var viewfile = new FileUri(settings.TemplateDir, $"{prefix}view.json");
                    var indexfile = new FileUri(settings.TemplateDir, $"{prefix}index.json");
                    try
                    {

                        File.WriteAllText(schemafile.PhysicalFilePath, schema);
                        File.WriteAllText(optionsfile.PhysicalFilePath, options);
                        if (!builderV2)
                        {
                            File.WriteAllText(builderfile.PhysicalFilePath, data);
                            File.WriteAllText(viewfile.PhysicalFilePath, view);
                            if (string.IsNullOrEmpty(index))
                            {
                                if (indexfile.FileExists)
                                {
                                    File.Delete(indexfile.PhysicalFilePath);
                                }
                            }
                            else
                            {
                                File.WriteAllText(indexfile.PhysicalFilePath, index);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        string mess = $"Error while saving file [{builderfile.FilePath}]";
                        App.Services.Logger.Error(mess, ex);
                        throw new Exception(mess, ex);
                    }
                }
                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    isValid = true
                });
            }
            catch (Exception exc)
            {
                App.Services.Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        private HttpResponseMessage ValidationFailure(DataNotValidException ex)
        {
            return Request.CreateResponse(HttpStatusCode.OK, new
            {
                isValid = false,
                validMessage = ex.Message
            });
        }

        private static bool IsValidBuilderKey(string key)
        {
            return string.IsNullOrEmpty(key) ||
                (key != "." && key != ".." && key.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);
        }

        private static string ResolveBuilderFilePath(FileUri file, string templatePath)
        {
            string fullPath;
            try
            {
                var mappedPath = file.PhysicalFilePath;
                if (string.IsNullOrEmpty(mappedPath))
                    return null;

                fullPath = Path.GetFullPath(mappedPath);
            }
            catch (System.Web.HttpException)
            {
                return null;
            }
            catch (ArgumentException)
            {
                return null;
            }
            catch (PathTooLongException)
            {
                return null;
            }

            var parentPath = Path.GetDirectoryName(fullPath);
            var trimmedTemplatePath = templatePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (parentPath == null ||
                !string.Equals(parentPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), trimmedTemplatePath, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetFileName(fullPath), file.FileName, StringComparison.Ordinal))
                return null;

            // Existing files must be ordinary files, not directories or links.
            try
            {
                var attributes = File.GetAttributes(fullPath);
                if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                    return null;
            }
            catch (FileNotFoundException)
            {
                // A builder file may not exist until its first save.
            }
            catch (DirectoryNotFoundException)
            {
                // A missing template directory is handled by the caller's file operation.
            }
            catch (PathTooLongException)
            {
                return null;
            }

            return fullPath;
        }


        #endregion
    }

    public class LookupRequestDTO
    {
        public int moduleid { get; set; }
        public int tabid { get; set; }
        public string dataMember { get; set; }
        /// <summary>
        /// Gets or sets the value field.
        /// </summary>
        /// <value>
        /// The Id field. 
        /// </value>
        public string valueField { get; set; }
        /// <summary>
        /// Gets or sets the text field.
        /// </summary>
        /// <value>
        /// The Display text.
        /// </value>
        public string textField { get; set; }
    }
    public class LookupDataRequestDTO
    {
        /// <summary>
        /// Gets or sets the data key.
        /// </summary>
        /// <value>
        /// Which additional data object to search. 
        /// </value>
        public string dataKey { get; set; }
        /// <summary>
        /// Gets or sets the data member.
        /// </summary>
        /// <value>
        /// Optional The data member of the data object to search. 
        /// </value>
        public string dataMember { get; set; }
        /// <summary>
        /// Gets or sets the value field.
        /// </summary>
        /// <value>
        /// The value field.
        /// </value>
        public string valueField { get; set; }
        /// <summary>
        /// Gets or sets the text field.
        /// </summary>
        /// <value>
        /// The text field.
        /// </value>
        public string textField { get; set; }
        public string childrenField { get; set; }
    }
    public class LookupCollectionRequestDTO
    {
        public string textField { get; set; }

        public string collection { get; set; }
    }
    public class LookupResultDTO
    {
        public string value { get; set; }
        public string text { get; set; }
    }

    public class ListDTO
    {
        public string query { get; set; }
    }
}

