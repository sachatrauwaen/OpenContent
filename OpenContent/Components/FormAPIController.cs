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

            if (!FormSubmitGuard.TryAcquireRateLimit(PortalSettings.PortalId, ActiveModule.ModuleID, context.Request))
                return ErrorsResponse("Too many submissions.");

            var form = req?.form;
            form?.Remove("Files");
            form?.Remove("formSettings");

            var data = new JObject { ["form"] = form };
            data["formSettings"] = formSettingsJson;

            if (formSettingsJson["Settings"]?["Captcha"]?.Value<bool>() == true)
            {
                if (form?["captcha"] == null || string.IsNullOrEmpty(form["captcha"].Value<string>()))
                    return ErrorsResponse("Captcha is required.");
                if (!IsValid(form["captcha"].Value<string>()))
                    return ErrorsResponse("Captcha is not valid.");
            }

            var module = OpenContentModuleConfig.Create(ActiveModule, PortalSettings);
            IDataSource ds = DataSourceManager.GetDataSource(module.Settings.Manifest.DataSource);
            var dsContext = OpenContentUtils.CreateDataContext(module, UserInfo.UserID);
            var dsItem = ds.Get(dsContext, req?.id);

            if (!FormSubmitGuard.IsFormSubmitAllowed(ds, dsContext, dsItem))
                return ErrorsResponse("Form submission is not allowed.");

            if (req?.form != null)
            {
                // the captcha answer is validated above and is not part of the stored form data
                if (formDef["schema"]?["properties"]?["captcha"] == null)
                    req.form.Remove("captcha");

                try
                {
                    req.form = OpenContentWriteUtils.SanitizeWithDefinition(req.form, formDef);
                }
                catch (DataNotValidException ex)
                {
                    return ErrorsResponse(ex.Message);
                }
                data["form"] = req.form;
                form = req.form;
            }

            var sessionId = Guid.NewGuid().ToString("N");
            var allowedKeys = FormSubmitGuard.GetAllowedMultipartKeys(formDef);
            List<FilesStatus> statuses;
            List<int> stagedFileIds;
            string uploadError;
            if (!TryUploadFormFiles(context, module, sessionId, allowedKeys, out statuses, out stagedFileIds, out uploadError))
            {
                FormSubmitGuard.DeleteStagedFormFiles(stagedFileIds, PortalSettings.PortalId);
                return ErrorsResponse(uploadError);
            }

            var allowedAttachmentFileIds = new HashSet<int>();
            var files = new JArray();
            if (form != null)
                form["Files"] = files;
            foreach (var item in statuses)
            {
                if (!item.success)
                    continue;
                allowedAttachmentFileIds.Add(item.id);
                var file = new JObject();
                file["id"] = item.id;
                file["name"] = item.name;
                file["url"] = FormUtils.ToAbsoluteUrl(item.url);
                files.Add(file);
            }
            data["__allowedFormAttachmentFileIds"] = new JArray(allowedAttachmentFileIds);

            const string action = "FormSubmit";
            try
            {
                var res = ds.Action(dsContext, action, dsItem, data);
                return Request.CreateResponse(HttpStatusCode.OK, res);
            }
            catch (Exception exc)
            {
                FormSubmitGuard.DeleteStagedFormFiles(stagedFileIds, PortalSettings.PortalId);
                App.Services.Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        private HttpResponseMessage ErrorsResponse(string message)
        {
            return Request.CreateResponse(HttpStatusCode.OK, new { errors = new List<string> { message } });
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

        private bool TryUploadFormFiles(
            HttpContextBase context,
            OpenContentModuleConfig module,
            string sessionId,
            HashSet<string> allowedMultipartKeys,
            out List<FilesStatus> statuses,
            out List<int> stagedFileIds,
            out string error)
        {
            statuses = new List<FilesStatus>();
            stagedFileIds = new List<int>();
            error = null;

            var fileManager = FileManager.Instance;
            var folderManager = FolderManager.Instance;
            int moduleId = module.DataModule.ModuleId;
            int portalId = PortalSettings.PortalId;
            int fileCount = context.Request.Files?.Count ?? 0;

            if (fileCount == 0)
                return true;

            if (fileCount > FormSubmitGuard.MaxFilesPerSubmit)
            {
                error = "Too many files in this submission.";
                return false;
            }

            if (allowedMultipartKeys == null || allowedMultipartKeys.Count == 0)
            {
                error = "File uploads are not allowed for this form.";
                return false;
            }

            string uploadFolder = OpenContentUploadPathUtils.GetFormSubmissionUploadFolder(moduleId, sessionId);
            if (string.IsNullOrEmpty(uploadFolder))
            {
                error = "Invalid upload path.";
                return false;
            }

            var userFolder = OpenContentUploadPathUtils.GetOrCreateSecureFolder(folderManager, portalId, uploadFolder);
            if (userFolder == null)
            {
                error = "Unable to create upload folder.";
                return false;
            }

            long totalBytes = 0;
            int maxFileBytes = FormSubmitGuard.MaxFileBytes;

            for (var i = 0; i < fileCount; i++)
            {
                var postedFile = context.Request.Files[i];
                if (postedFile == null || postedFile.ContentLength == 0)
                    continue;

                string multipartKey = context.Request.Files.AllKeys != null ? context.Request.Files.AllKeys[i] : null;
                if (!FormSubmitGuard.IsMultipartKeyAllowed(multipartKey, allowedMultipartKeys))
                {
                    error = "File upload is not allowed for field '" + (multipartKey ?? "") + "'.";
                    return false;
                }

                if (postedFile.ContentLength > maxFileBytes)
                {
                    error = "A file exceeds the maximum allowed size.";
                    return false;
                }

                totalBytes += postedFile.ContentLength;
                if (totalBytes > FormSubmitGuard.MaxTotalBytesPerSubmit)
                {
                    error = "Total upload size exceeds the maximum allowed.";
                    return false;
                }

                var fileName = FileUploadController.CleanUpFileName(Path.GetFileName(postedFile.FileName));
                if (!IsAllowedExtension(fileName))
                {
                    error = "File type not allowed: " + fileName;
                    return false;
                }

                int suffix = 0;
                string baseFileName = Path.GetFileNameWithoutExtension(fileName);
                string extension = Path.GetExtension(fileName);
                var fileInfo = fileManager.GetFile(userFolder, fileName);
                while (fileInfo != null)
                {
                    suffix++;
                    fileName = baseFileName + "-" + suffix + extension;
                    fileInfo = fileManager.GetFile(userFolder, fileName);
                }

                try
                {
                    fileInfo = fileManager.AddFile(userFolder, fileName, postedFile.InputStream, true);
                }
                catch (Exception ex)
                {
                    App.Services.Logger.Error(ex);
                    error = "File upload failed.";
                    return false;
                }

                stagedFileIds.Add(fileInfo.FileId);
                var fileIcon = IconController.IconURL("Ext" + fileInfo.Extension, "32x32");
                if (!File.Exists(context.Server.MapPath(fileIcon)))
                    fileIcon = IconController.IconURL("File", "32x32");

                statuses.Add(new FilesStatus
                {
                    success = true,
                    name = fileName,
                    extension = fileInfo.Extension,
                    type = fileInfo.ContentType,
                    size = postedFile.ContentLength,
                    progress = "1.0",
                    url = fileManager.GetUrl(fileInfo),
                    thumbnail_url = fileIcon,
                    message = "success",
                    id = fileInfo.FileId,
                });
            }

            return true;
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