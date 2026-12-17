using DotNetNuke.Common;
using DotNetNuke.Common.Utilities;
using DotNetNuke.Entities.Host;
using DotNetNuke.Entities.Icons;
using DotNetNuke.Security;
using DotNetNuke.Services.Authentication.OAuth;
using DotNetNuke.Services.Cache;
using DotNetNuke.Services.FileSystem;
using DotNetNuke.Web.Api;
using DotNetNuke.Web.Api.Internal;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Satrabel.OpenContent.Components.Alpaca;
using Satrabel.OpenContent.Components.Datasource;
using Satrabel.OpenContent.Components.Dnn;
using Satrabel.OpenContent.Components.Form;
using Satrabel.OpenContent.Components.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using System.Web.Caching;
using System.Web.Http;
using System.Web.Security;
using System.Web.UI.WebControls;

namespace Satrabel.OpenContent.Components
{
    [SupportedModules("OpenContent")]
    public class FormAPIController : DnnApiController
    {

        private const string RENDERURLDEFAULT = "/DesktopModules/Admin/Security/ImageChallenge.captcha.aspx";
        private const string CAPTCHAWIDTH = "130";
        private const string CAPTCHAHEIGHT = "40";

        private const string BACKGROUNDIMAGE = "";
        private static string separator = ":-:";

        internal const string KEY = "captcha";
        private const int EXPIRATIONDEFAULT = 120;
        private const int LENGTHDEFAULT = 6;
        private const string CHARSDEFAULT = "abcdefghijklmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";

        [HttpGet]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.View)]
        public HttpResponseMessage Form(string key)
        {
            //string template = (string)ActiveModule.ModuleSettings["template"];

            JObject json = new JObject();
            try
            {
                OpenContentSettings settings = ActiveModule.OpenContentSettings();
                if (settings.TemplateAvailable)
                {
                    var formBuilder = new FormBuilder(settings.TemplateDir);
                    json = formBuilder.BuildForm(key);

                    if (UserInfo.UserID > 0 && json["schema"] is JObject)
                    {
                        json["schema"] = FormUtils.InitFields(json["schema"] as JObject, UserInfo);
                    }
                }
                return Request.CreateResponse(HttpStatusCode.OK, json);
            }
            catch (Exception exc)
            {
                LoggingUtils.ProcessApiLoadException(this, exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [HttpPost]
        [IFrameSupportedValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.View)]
        public HttpResponseMessage Submit()
        {
            var context = HttpContextSource.Current;
            var dataField = context.Request.Form["data"];
            if (string.IsNullOrEmpty(dataField))
                return ErrorsResponse("Invalid submission data.");

            SubmitDTO req;
            try
            {
                req = JsonConvert.DeserializeObject<SubmitDTO>(dataField);
            }
            catch (JsonException)
            {
                return ErrorsResponse("Invalid submission data.");
            }

            JObject formDef;
            JObject formSettingsJson;
            string contextError;
            if (!FormSubmitGuard.TryGetFormContext(ActiveModule, out formDef, out formSettingsJson, out contextError))
                return ErrorsResponse(contextError);

            if (req?.form == null)
                return ErrorsResponse("Invalid submission data.");

            var form = req.form;
            form.Remove("Files");
            form.Remove("formSettings");

            var data = new JObject { ["form"] = form };
            data["formSettings"] = formSettingsJson;

            if (formSettingsJson["Settings"]?["Captcha"]?.Value<bool>() == true)
            {
                if (form?["captcha"] == null || string.IsNullOrEmpty(form["captcha"].Value<string>()))
                    return ErrorsResponse("Captcha is required.");
                if (!IsValid(form["captcha"].Value<string>()))
                    return ErrorsResponse("Captcha is not valid.");
            }

            if (formDef["schema"]?["properties"]?["captcha"] == null)
                form.Remove("captcha");

            try
            {
                form = OpenContentWriteUtils.SanitizeWithDefinition(form, formDef);
            }
            catch (DataNotValidException ex)
            {
                return ErrorsResponse(ex.Message);
            }

            data["form"] = form;

            var statuses = new List<FilesStatus>();
            try
            {
                var files = new JArray();
                if (form != null)
                    form["Files"] = files;
                //only accept uploaded files when the form definition contains a file field
                if (HasFileField(formDef["options"]))
                {
                    //todo can we eliminate the HttpContext here
                    UploadWholeFile(HttpContextSource.Current, statuses);
                }
                int i = 1;
                foreach (var item in statuses)
                {
                    var file = new JObject();
                    file["id"] = item.id;
                    file["name"] = item.name;
                    file["url"] = FormUtils.ToAbsoluteUrl(item.url);
                    files.Add(file);
                    //form["File"+i] = OpenFormUtils.ToAbsoluteUrl(item.url);                    
                    i++;
                }
            }
            catch (Exception exc)
            {
                App.Services.Logger.Error(exc);
            }
            try
            {
                var module = OpenContentModuleConfig.Create(ActiveModule, PortalSettings);
                IDataSource ds = DataSourceManager.GetDataSource(module.Settings.Manifest.DataSource);
                var dsContext = OpenContentUtils.CreateDataContext(module, UserInfo.UserID);
                var dsItem = ds.Get(dsContext, req.id);
                var res = ds.Action(dsContext, string.IsNullOrEmpty(req.action) ? "FormSubmit" : req.action, dsItem, data);
                return Request.CreateResponse(HttpStatusCode.OK, res);
            }
            catch (Exception exc)
            {
                App.Services.Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        private HttpResponseMessage ErrorsResponse(string message)
        {
            return Request.CreateResponse(HttpStatusCode.OK, new { errors = new List<string> { message } });
        }

        /// <summary>
        /// Checks (recursively) whether the Alpaca options contain a field of type "file".
        /// </summary>
        private static bool HasFileField(JToken options)
        {
            var fields = options?["fields"] as JObject;
            if (fields != null)
            {
                foreach (var prop in fields.Properties())
                {
                    var fieldOptions = prop.Value as JObject;
                    if (fieldOptions == null) continue;

                    var type = fieldOptions["type"]?.Type == JTokenType.String ? fieldOptions["type"].Value<string>() : null;
                    if (string.Equals(type, "file", StringComparison.OrdinalIgnoreCase))
                        return true;

                    if (HasFileField(fieldOptions) || HasFileField(fieldOptions["items"]))
                        return true;
                }
            }
            return false;
        }

        private bool IsValid(string userData)
        {
            var cacheKey = string.Format(DataCache.CaptchaCacheKey, userData);
            var cacheObj = DataCache.GetCache(cacheKey);
            var isValid = false;
            if (cacheObj == null)
            {
                isValid = false;
            }
            else
            {
                isValid = true;
                DataCache.RemoveCache(cacheKey);
            }

            return isValid;
        }

        private void UploadWholeFile(HttpContextBase context, ICollection<FilesStatus> statuses)
        {
            IFileManager _fileManager = FileManager.Instance;
            IFolderManager _folderManager = FolderManager.Instance;
            for (var i = 0; i < context.Request.Files.Count; i++)
            {
                var file = context.Request.Files[i];
                if (file == null) continue;

                var fileName = FileUploadController.CleanUpFileName(Path.GetFileName(file.FileName));


                if (IsAllowedExtension(fileName))
                {
                    var module = OpenContentModuleConfig.Create(ActiveModule, PortalSettings);
                    int itemUserId = 0;
                    int.TryParse(context.Request.Form["itemId"], out itemUserId);
                    string uploadfolder = OpenContentUploadPathUtils.ResolveUploadFolder(
                        module,
                        PortalSettings,
                        _folderManager,
                        context.Request.Form["uploadfolder"],
                        false,
                        context.Request.Form["itemKey"],
                        itemUserId,
                        UploadFolderKind.Form);
                    if (!OpenContentUploadPathUtils.IsAllowedUploadPath(uploadfolder, module.DataModule.ModuleId, allowUserFolderPaths: true))
                    {
                        statuses.Add(new FilesStatus
                        {
                            success = false,
                            name = fileName,
                            message = "Invalid upload folder."
                        });
                        continue;
                    }

                    var userFolder = _folderManager.GetFolder(PortalSettings.PortalId, uploadfolder);
                    if (userFolder == null)
                    {
                        // Get folder mapping
                        var folderMapping = FolderMappingController.Instance.GetFolderMapping(PortalSettings.PortalId, "Secure");
                        userFolder = _folderManager.AddFolder(folderMapping, uploadfolder);
                        //userFolder = _folderManager.AddFolder(PortalSettings.PortalId, uploadfolder);
                    }
                    int suffix = 0;
                    string baseFileName = Path.GetFileNameWithoutExtension(fileName);
                    string extension = Path.GetExtension(fileName);
                    var fileInfo = _fileManager.GetFile(userFolder, fileName);
                    while (fileInfo != null)
                    {
                        suffix++;
                        fileName = baseFileName + "-" + suffix + extension;
                        fileInfo = _fileManager.GetFile(userFolder, fileName);
                    }
                    fileInfo = _fileManager.AddFile(userFolder, fileName, file.InputStream, true);
                    var fileIcon = IconController.IconURL("Ext" + fileInfo.Extension, "32x32");
                    if (!File.Exists(context.Server.MapPath(fileIcon)))
                    {
                        fileIcon = IconController.IconURL("File", "32x32");
                    }

                    statuses.Add(new FilesStatus
                    {
                        success = true,
                        name = fileName,
                        extension = fileInfo.Extension,
                        type = fileInfo.ContentType,
                        size = file.ContentLength,
                        progress = "1.0",
                        url = _fileManager.GetUrl(fileInfo),
                        thumbnail_url = fileIcon,
                        message = "success",
                        id = fileInfo.FileId,
                    });
                }
                else
                {
                    statuses.Add(new FilesStatus
                    {
                        success = false,
                        name = fileName,
                        message = "File type not allowed."
                    });
                }
            }

        }

        private static bool IsAllowedExtension(string fileName)
        {
            var extension = Path.GetExtension(fileName);

            //regex matches a dot followed by 1 or more chars followed by a semi-colon
            //regex is meant to block files like "foo.asp;.png" which can take advantage
            //of a vulnerability in IIS6 which treasts such files as .asp, not .png
            return !string.IsNullOrEmpty(extension)
                   && Host.AllowedExtensionWhitelist.IsAllowedExtension(extension)
                   && !Regex.IsMatch(fileName, @"\..+;");
        }

        [HttpGet]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.View)]
        public HttpResponseMessage GetCaptchaUrl()
        {
            return Request.CreateResponse(HttpStatusCode.OK, GetUrl());
        }

        private string GetUrl()
        {
            var captchaText = GetNextCaptcha();
            var url = RENDERURLDEFAULT;
            url += "?" + KEY + "=" + Encrypt(this.EncodeTicket(captchaText), DateTime.Now.AddSeconds(EXPIRATIONDEFAULT));

            // Append the Alias to the url so that it doesn't lose track of the alias it's currently on

            url += "&alias=" + this.PortalSettings.PortalAlias.HTTPAlias;
            return url;
        }

        private static string Encrypt(string content, DateTime expiration)
        {
            var ticket = new FormsAuthenticationTicket(1, HttpContext.Current.Request.UserHostAddress, DateTime.Now, expiration, false, content);
            return FormsAuthentication.Encrypt(ticket);
        }

        /// <summary>Encodes the querystring to pass to the Handler.</summary>
        private string EncodeTicket(string captchaText)
        {
            var sb = new StringBuilder();

            sb.Append(CAPTCHAWIDTH);
            sb.Append(separator + CAPTCHAHEIGHT);
            sb.Append(separator + captchaText);
            sb.Append(separator + BACKGROUNDIMAGE);

            return sb.ToString();
        }

        protected virtual string GetNextCaptcha()
        {
            var sb = new StringBuilder();
            var rand = new Random();
            int n;
            var intMaxLength = CHARSDEFAULT.Length;

            for (n = 0; n <= LENGTHDEFAULT - 1; n++)
            {
                sb.Append(CHARSDEFAULT.Substring(rand.Next(intMaxLength), 1));
            }

            var challenge = sb.ToString();

            // NOTE: this could be a problem in a web farm using in-memory caching where
            // the request might go to another server in the farm. Also, in a system
            // with a single server or web-farm, the cache might be cleared
            // which will cause a problem in such case unless sticky sessions are used.
            var cacheKey = string.Format(DataCache.CaptchaCacheKey, challenge);
            DataCache.SetCache(
                cacheKey,
                challenge,
                (DNNCacheDependency)null,
                DateTime.Now.AddSeconds(EXPIRATIONDEFAULT + 1),
                Cache.NoSlidingExpiration,
                CacheItemPriority.AboveNormal,
                null);
            return challenge;
        }
    }

    public class SubmitDTO
    {
        public JObject form { get; set; }
        public string id { get; set; }
        public string action { get; set; }

        //public string captcha { get; set; }
    }
}