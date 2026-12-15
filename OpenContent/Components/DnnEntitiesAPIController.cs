#region Copyright

// 
// Copyright (c) 2015
// by Satrabel
// 

#endregion

#region Using Statements

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Web.Http;
using DotNetNuke.Web.Api;
using System.IO;
using DotNetNuke.Security;
using DotNetNuke.Security.Permissions;
using DotNetNuke.Entities.Tabs;
using DotNetNuke.Common;
using DotNetNuke.Services.FileSystem;
using System.Drawing;
using System.Drawing.Imaging;
using DotNetNuke.Entities.Portals;
using Satrabel.OpenContent.Components.TemplateHelpers;
using System.Text.RegularExpressions;
using Satrabel.OpenContent.Components.Dnn;
using DotNetNuke.Entities.Users;
using DotNetNuke.Entities.Host;
using Satrabel.OpenContent.Components.Manifest;

#endregion

namespace Satrabel.OpenContent.Components
{

    public class DnnEntitiesAPIController : DnnApiController
    {
        private static readonly ILogAdapter Logger = App.Services.CreateLogger(typeof(DnnEntitiesAPIController));
        private static readonly TimeSpan FilterRegexMatchTimeout = TimeSpan.FromMilliseconds(100);

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.Edit)]
        [HttpGet]
        public HttpResponseMessage Tabs(string q, string l)
        {
            try
            {
                var tabs = TabController.GetTabsBySortOrder(PortalSettings.PortalId).Where(t => t.ParentId != PortalSettings.AdminTabId)
                    .Where(t => t.TabName.ToLower().Contains(q.ToLower()))
                    .Select(t => new
                    {
                        name = t.TabName + " (" + t.TabPath.Replace("//", "/").Replace("/" + t.TabName + "/", "") + " " + l + ")",
                        value = (new System.Uri(NavigateUrl(t, l, PortalSettings))).PathAndQuery
                    });
                return Request.CreateResponse(HttpStatusCode.OK, tabs);
            }
            catch (Exception exc)
            {
                Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        private static string NavigateUrl(TabInfo t, string culture, PortalSettings portalsettings)
        {
            return Globals.NavigateURL(t.TabID, false, portalsettings, "", culture);
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.Edit)]
        [HttpGet]
        public HttpResponseMessage Images(string q, string d)
        {
            try
            {
                var folderManager = FolderManager.Instance;
                var portalFolder = folderManager.GetFolder(PortalSettings.PortalId, d ?? "");
                var files = folderManager.GetFiles(portalFolder, true);
                files = files.Where(f => f.IsImageFile());
                if (q != "*")
                {
                    files = files.Where(f => f.FileName.ToLower().Contains(q.ToLower()));
                }
                //files = files.Where(f => IsImageFile(f)).Where(f => f.FileName.ToLower().Contains(q.ToLower()));
                var res = files.Select(f => new { value = PortalSettings.HomeDirectory + f.RelativePath, name = f.FileName + " (" + f.Folder + ")" });
                return Request.CreateResponse(HttpStatusCode.OK, res);
            }
            catch (Exception exc)
            {
                Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }
        /// <summary>
        /// Imageses the lookup.
        /// </summary>
        /// <param name="q">The string that should be Contained in the name of the file (case insensitive). Use * to get all the files.</param>
        /// <param name="d">The Folder path to retrieve</param>
        /// <returns></returns>
        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.Edit)]
        [HttpGet]
        public HttpResponseMessage ImagesLookup(string q, string d)
        {
            try
            {
                if (string.IsNullOrEmpty(d))
                {
                    var exc = new ArgumentException("Folder path not specified. Missing ['folder': 'FolderPath'] in optionfile? ");
                    Logger.Error(exc);
                    return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
                }
                var folderManager = FolderManager.Instance;
                var portalFolder = folderManager.GetFolder(PortalSettings.PortalId, d ?? "");
                if (portalFolder == null)
                {
                    var exc = new ArgumentException("Folder path not found. Adjust ['folder': " + d + "] in optionfile. ");
                    Logger.Error(exc);
                    return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
                }
                var files = folderManager.GetFiles(portalFolder, true);
                files = files.Where(f => f.IsImageFile());
                if (q != "*" && !string.IsNullOrEmpty(q))
                {
                    files = files.Where(f => f.FileName.ToLower().Contains(q.ToLower()));
                }
                int folderLength = d == null ? 0 : d.Length;

                var res = files.Select(f => new
                {
                    value = f.FileId.ToString(),
                    url = ImageHelper.GetImageUrl(f, new Ratio(40, 40)),  //todo for install in application folder is dat niet voldoende ???
                    text = f.Folder.Substring(folderLength).TrimStart('/') + f.FileName
                }).Take(1000);

                return Request.CreateResponse(HttpStatusCode.OK, res);
            }
            catch (Exception exc)
            {
                Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.View)]
        [HttpGet]
        public HttpResponseMessage ImagesLookupExt(string q, string folder, string itemKey = "")
        {
            return ImagesLookupSecure(q, folder, false, itemKey);
        }

        /// <summary>
        /// Imageses the lookup.
        /// </summary>
        /// <param name="q">The string that should be Contained in the name of the file (case insensitive). Use * to get all the files.</param>
        /// <param name="folder">The Folder path to retrieve</param>
        /// <param name="itemId"></param>
        /// <returns></returns>
        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.View)]
        [HttpGet]
        public HttpResponseMessage ImagesLookupSecure(string q, string folder, bool secure, string itemKey = "", string itemId = "")
        {
            var module = OpenContentModuleConfig.Create(ActiveModule, PortalSettings);
            var manifest = module.Settings.Template.Manifest;
            if (!DnnPermissionsUtils.HasEditPermissionsForItemContext(module, PortalSettings, manifest.GetEditRole(), manifest.GetEditRoleAllItems(), itemId))
            {
                return Request.CreateResponse(HttpStatusCode.Unauthorized);
            }

            try
            {
                var folderManager = FolderManager.Instance;

                string imageFolder = OpenContentUploadPathUtils.ResolveBrowseFolder(
                    module,
                    PortalSettings,
                    folderManager,
                    folder,
                    secure,
                    itemKey,
                    itemId);

                IFolderInfo dnnFolder;
                if (!OpenContentUploadPathUtils.TryGetExistingAllowedFolder(
                        folderManager,
                        module,
                        PortalSettings,
                        imageFolder,
                        itemId,
                        out dnnFolder))
                {
                    return Request.CreateResponse(HttpStatusCode.OK, new string[0]);
                }

                var files = folderManager.GetFiles(dnnFolder, true);
                files = files.Where(f => f.IsImageFile());
                if (q != "*" && !string.IsNullOrEmpty(q))
                {
                    files = files.Where(f => f.FileName.ToLower().Contains(q.ToLower()));
                }
                int folderLength = dnnFolder.FolderPath?.Length ?? 0;
                var res = files.Select(f => new
                {
                    id = f.FileId.ToString(),
                    thumbUrl = ImageHelper.GetImageUrl(f, new Ratio(40, 40)),  //todo for install in application folder is dat niet voldoende ???
                    url = FileManager.Instance.GetUrl(f).RemoveCachebuster(),
                    text = f.Folder.Substring(folderLength).TrimStart('/') + f.FileName,
                    filename = f.FileName,
                    width = f.Width,
                    height = f.Height
                }).Take(1000);

                return Request.CreateResponse(HttpStatusCode.OK, res);
            }
            catch (Exception exc)
            {
                Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }


        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.View)]
        [HttpGet]
        public HttpResponseMessage FilesLookup(string q, string d, string filter = "")
        {
            var module = OpenContentModuleConfig.Create(ActiveModule, PortalSettings);
            var manifest = module.Settings.Template.Manifest;
            if (!DnnPermissionsUtils.HasModuleWideEditPermissions(module, manifest.GetEditRole(), manifest.GetEditRoleAllItems()))
            {
                return Request.CreateResponse(HttpStatusCode.Unauthorized);
            }

            try
            {
                var folderManager = FolderManager.Instance;
                var fileManager = FileManager.Instance;
                IFolderInfo portalFolder;
                if (!OpenContentUploadPathUtils.TryGetExistingAllowedFolder(
                        folderManager,
                        module,
                        PortalSettings,
                        d,
                        null,
                        out portalFolder))
                {
                    return Request.CreateResponse(HttpStatusCode.OK, new object[0]);
                }

                var files = folderManager.GetFiles(portalFolder, true);
                if (q != "*" && !string.IsNullOrEmpty(q))
                {
                    files = files.Where(f => f.FileName.ToLower().Contains(q.ToLower()));
                }
                Regex filterRx;
                if (TryCreateFilterRegex(filter, out filterRx))
                {
                    files = files.Where(f => FilterRegexIsMatch(filterRx, f.FileName));
                }
                int folderLength = portalFolder.FolderPath?.Length ?? 0;
                var res = files.Select(f => new { value = f.FileId.ToString(), url = fileManager.GetUrl(f), text = f.Folder.Substring(folderLength).TrimStart('/') + f.FileName /*+ (string.IsNullOrEmpty(f.Folder) ? "" : " (" + f.Folder.Trim('/') + ")")*/ });
                return Request.CreateResponse(HttpStatusCode.OK, res);
            }
            catch (Exception exc)
            {
                Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.View)]
        [HttpGet]
        public HttpResponseMessage FilesLookupSecure(string q, string folder, bool secure, string filter = "", string itemKey = "", string itemId = "")
        {
            var module = OpenContentModuleConfig.Create(ActiveModule, PortalSettings);
            var manifest = module.Settings.Template.Manifest;
            if (!DnnPermissionsUtils.HasEditPermissionsForItemContext(module, PortalSettings, manifest.GetEditRole(), manifest.GetEditRoleAllItems(), itemId))
            {
                return Request.CreateResponse(HttpStatusCode.Unauthorized);
            }
            try
            {
                var folderManager = FolderManager.Instance;

                string filesFolder = OpenContentUploadPathUtils.ResolveBrowseFolder(
                    module,
                    PortalSettings,
                    folderManager,
                    folder,
                    secure,
                    itemKey,
                    itemId);

                var fileManager = FileManager.Instance;
                IFolderInfo portalFolder;
                if (!OpenContentUploadPathUtils.TryGetExistingAllowedFolder(
                        folderManager,
                        module,
                        PortalSettings,
                        filesFolder,
                        itemId,
                        out portalFolder))
                {
                    return Request.CreateResponse(HttpStatusCode.OK, new string[0]);
                }
                var files = folderManager.GetFiles(portalFolder, true);
                if (q != "*" && !string.IsNullOrEmpty(q))
                {
                    files = files.Where(f => f.FileName.ToLower().Contains(q.ToLower()));
                }
                Regex filterRx;
                if (TryCreateFilterRegex(filter, out filterRx))
                {
                    files = files.Where(f => FilterRegexIsMatch(filterRx, f.FileName));
                }
                int folderLength = portalFolder.FolderPath?.Length ?? 0;
                var res = files.Select(f => new
                {
                    value = f.FileId.ToString(),
                    url = fileManager.GetUrl(f),
                    filename = f.FileName,
                    text = f.Folder.Substring(folderLength).TrimStart('/') + f.FileName /*+ (string.IsNullOrEmpty(f.Folder) ? "" : " (" + f.Folder.Trim('/') + ")")*/
                });
                return Request.CreateResponse(HttpStatusCode.OK, res);
            }
            catch (Exception exc)
            {
                Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.View)]
        [HttpGet]
        public HttpResponseMessage FilesLookup(string q, string d, string filter, int pageIndex, int pageSize)
        {
            var module = OpenContentModuleConfig.Create(ActiveModule, PortalSettings);
            var manifest = module.Settings.Template.Manifest;
            if (!DnnPermissionsUtils.HasModuleWideEditPermissions(module, manifest.GetEditRole(), manifest.GetEditRoleAllItems()))
            {
                return Request.CreateResponse(HttpStatusCode.Unauthorized);
            }
            try
            {
                var folderManager = FolderManager.Instance;
                var fileManager = FileManager.Instance;
                IFolderInfo portalFolder;
                if (!OpenContentUploadPathUtils.TryGetExistingAllowedFolder(
                        folderManager,
                        module,
                        PortalSettings,
                        d,
                        null,
                        out portalFolder))
                {
                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        items = new object[0],
                        total = 0,
                        pageIndex,
                        pageSize
                    });
                }

                var files = folderManager.GetFiles(portalFolder, true);
                if (q != "*" && !string.IsNullOrEmpty(q))
                {
                    files = files.Where(f => f.FileName.ToLower().Contains(q.ToLower()));
                }
                Regex filterRx;
                if (TryCreateFilterRegex(filter, out filterRx))
                {
                    files = files.Where(f => FilterRegexIsMatch(filterRx, f.FileName));
                }
                int total = files.Count();
                if (pageIndex > 0 && pageSize > 0)
                {
                    files = files.Skip((pageIndex - 1) * pageSize).Take(pageSize);
                }
                int folderLength = portalFolder.FolderPath?.Length ?? 0;
                var res = files.Select(f => new { id = f.FileId.ToString(), url = fileManager.GetUrl(f), text = f.Folder.Substring(folderLength).TrimStart('/') + f.FileName /*+ (string.IsNullOrEmpty(f.Folder) ? "" : " (" + f.Folder.Trim('/') + ")")*/ });
                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    items = res,
                    total = total,
                    pageIndex,
                    pageSize
                });
            }
            catch (Exception exc)
            {
                Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }



        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.Edit)]
        [HttpGet]
        public HttpResponseMessage FoldersLookup(string q, string d, string filter = "")
        {
            try
            {
                IEnumerable<IFolderInfo> folders = new List<IFolderInfo>();
                var folderManager = FolderManager.Instance;
                var fileManager = FileManager.Instance;
                var portalFolder = folderManager.GetFolder(PortalSettings.PortalId, d ?? "");
                if (portalFolder != null)
                {
                    folders = GetFolders(folderManager, portalFolder);

                    if (q != "*" && !string.IsNullOrEmpty(q))
                    {
                        folders = folders.Where(f => f.FolderName.ToLower().Contains(q.ToLower()));
                    }
                    Regex filterRx;
                    if (TryCreateFilterRegex(filter, out filterRx))
                    {
                        folders = folders.Where(f => FilterRegexIsMatch(filterRx, f.FolderName));
                    }
                }
                int folderLength = (d == null) ? 0 : d.Length;

                var res = folders.Select(f => new { value = f.FolderID.ToString(), url = f.FolderPath, text = f.FolderPath.Substring(folderLength).Trim('/') });

                return Request.CreateResponse(HttpStatusCode.OK, res);
            }
            catch (Exception exc)
            {
                Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        private static IEnumerable<IFolderInfo> GetFolders(IFolderManager folderManager, IFolderInfo portalFolder)
        {
            var folders = new List<IFolderInfo>();
            foreach (var item in folderManager.GetFolders(portalFolder))
            {
                folders.Add(item);
                folders.AddRange(GetFolders(folderManager, item));
            }
            return folders;
        }

        private bool TryGetViewableFile(int fileId, out IFileInfo file)
        {
            file = null;
            if (fileId <= 0)
                return false;

            var fileManager = FileManager.Instance;
            file = fileManager.GetFile(fileId);
            if (file == null || file.PortalId != PortalSettings.PortalId)
                return false;

            var folder = FolderManager.Instance.GetFolder(file.FolderId);
            if (folder == null || folder.PortalID != PortalSettings.PortalId)
                return false;

            var folderInfo = folder as FolderInfo;
            if (folderInfo == null || !FolderPermissionController.CanViewFolder(folderInfo))
                return false;

            return true;
        }

        private static bool TryCreateFilterRegex(string filter, out Regex regex)
        {
            regex = null;
            if (string.IsNullOrEmpty(filter))
                return false;

            try
            {
                regex = new Regex(filter, RegexOptions.IgnoreCase, FilterRegexMatchTimeout);
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private static bool FilterRegexIsMatch(Regex regex, string input)
        {
            if (regex == null || input == null)
                return false;

            try
            {
                return regex.IsMatch(input);
            }
            catch (RegexMatchTimeoutException)
            {
                return false;
            }
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.Edit)]
        [HttpGet]
        public HttpResponseMessage TabsLookup(string q, string l)
        {
            try
            {
                var tabs = TabController.GetTabsBySortOrder(PortalSettings.PortalId)
                            .Where(t => t.ParentId != PortalSettings.AdminTabId);
                if (q != "*" && !string.IsNullOrEmpty(q))
                {
                    tabs = tabs.Where(t => t.TabName.ToLower().Contains(q.ToLower()));
                }
                var tabsDtos = tabs.Select(t => new
                {
                    value = t.TabID,
                    text = t.TabName + " (" + t.TabPath.Replace("//", "/").Replace("/" + t.TabName + "/", "") + " " + l + ")",
                    url = (new System.Uri(NavigateUrl(t, l, PortalSettings))).PathAndQuery
                });
                return Request.CreateResponse(HttpStatusCode.OK, tabsDtos);
            }
            catch (Exception exc)
            {
                Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.Edit)]
        [HttpGet]
        public HttpResponseMessage RoleLookup(string q)
        {
            try
            {
                var roles = DotNetNuke.Security.Roles.RoleController.Instance.GetRoles(PortalSettings.PortalId).AsQueryable();
                if (q != "*" && !string.IsNullOrEmpty(q))
                {
                    roles = roles.Where(t => t.RoleName.ToLower().Contains(q.ToLower()));
                }
                var rolesDtos = roles.Select(t => new { value = t.RoleID.ToString(), text = t.RoleName }).ToList();
                rolesDtos.Add(new { value = "Unauthenticated", text = "Unauthenticated" });
                rolesDtos.Add(new { value = "AllUsers", text = "All Users" });

                return Request.CreateResponse(HttpStatusCode.OK, rolesDtos);
            }
            catch (Exception exc)
            {
                Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.Edit)]
        [HttpGet]
        public HttpResponseMessage UserRoleLookup(string q)
        {
            try
            {
                var roles = DotNetNuke.Security.Roles.RoleController.Instance.GetRoles(PortalSettings.PortalId).AsQueryable();

                roles = roles.Where(r => r.RoleName != "Administrators" 
                                    && r.RoleName != "Registered Users" 
                                    && r.RoleName != "Unverified Users");
                if (q != "*" && !string.IsNullOrEmpty(q))
                {
                    roles = roles.Where(t => t.RoleName.ToLower().Contains(q.ToLower()));
                }
                var rolesDtos = roles.Select(t => new { value = t.RoleID.ToString(), text = t.RoleName }).ToList();
                return Request.CreateResponse(HttpStatusCode.OK, rolesDtos);
            }
            catch (Exception exc)
            {
                Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.Edit)]
        [HttpGet]
        public HttpResponseMessage FileUrl(int fileid)
        {
            try
            {
                IFileInfo file;
                if (!TryGetViewableFile(fileid, out file))
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized);
                }

                return Request.CreateResponse(HttpStatusCode.OK, FileManager.Instance.GetUrl(file));
            }
            catch (Exception exc)
            {
                Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.Edit)]
        [HttpGet]
        public HttpResponseMessage FileInfo(int fileid, string folder = "")
        {
            try
            {
                IFileInfo f;
                if (!TryGetViewableFile(fileid, out f))
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized);
                }

                var fileManager = FileManager.Instance;
                int folderLength = folder == null ? 0 : folder.Length;
                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    id = f.FileId.ToString(),
                    url = fileManager.GetUrl(f),
                    text = f.Folder.Substring(folderLength).TrimStart('/') + f.FileName

                });
            }
            catch (Exception exc)
            {
                Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.View)]
        [HttpGet]
        public HttpResponseMessage Files(string q, string d)
        {
            var module = OpenContentModuleConfig.Create(ActiveModule, PortalSettings);
            var manifest = module.Settings.Template.Manifest;
            if (!DnnPermissionsUtils.HasModuleWideEditPermissions(module, manifest.GetEditRole(), manifest.GetEditRoleAllItems()))
            {
                return Request.CreateResponse(HttpStatusCode.Unauthorized);
            }
            try
            {
                var folderManager = FolderManager.Instance;
                var fileManager = FileManager.Instance;
                var portalFolder = folderManager.GetFolder(PortalSettings.PortalId, d ?? "");
                var files = folderManager.GetFiles(portalFolder, true);
                //files = files.Where(f => IsImageFile(f));
                if (q != "*")
                {
                    files = files.Where(f => f.FileName.ToLower().Contains(q.ToLower()));
                }
                //files = files.Where(f => IsImageFile(f)).Where(f => f.FileName.ToLower().Contains(q.ToLower()));
                var res = files.Select(f => new { value = PortalSettings.HomeDirectory + f.RelativePath, name = f.FileName + " (" + f.Folder + ")" });
                return Request.CreateResponse(HttpStatusCode.OK, res);
            }
            catch (Exception exc)
            {
                Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.View)]
        [HttpPost]
        public HttpResponseMessage CropImage(CropResizeDTO cropData)
        {
            var module = OpenContentModuleConfig.Create(ActiveModule, PortalSettings);
            var manifest = module.Settings.Template.Manifest;
            if (!DnnPermissionsUtils.HasEditPermissions(module, manifest.GetEditRole(), manifest.GetEditRoleAllItems(), module.UserId, isCreate: true))
            {
                return Request.CreateResponse(HttpStatusCode.Unauthorized);
            }

            FilesStatus fs = null;
            try
            {
                if (cropData?.crop == null)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "Invalid crop data.");
                }

                var res = new CropResizeResultDTO()
                {
                    crop = new CropDTO()
                    {
                        x = cropData.crop.x,
                        y = cropData.crop.y,
                        width = cropData.crop.width,
                        height = cropData.crop.height
                    }
                };
                var folderManager = FolderManager.Instance;
                var fileManager = FileManager.Instance;
                int moduleId = module.DataModule.ModuleId;
                var file = ResolveCropSourceFile(fileManager, cropData.url);
                if (file == null)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "Invalid image.");
                }

                bool sourceIsSecure;
                IFolderInfo sourceFolder;
                if (!OpenContentUploadPathUtils.TryAuthorizeCropSource(file, module, PortalSettings, folderManager, null, out sourceFolder, out sourceIsSecure))
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized);
                }

                string cropfolder = OpenContentUploadPathUtils.GetDefaultUploadFolder(moduleId, sourceIsSecure, UploadFolderKind.Cropped);
                var safeItemKey = OpenContentUploadPathUtils.SanitizeItemKey(cropData.itemKey);
                if (!string.IsNullOrEmpty(safeItemKey))
                {
                    cropfolder += "/" + safeItemKey;
                }
                cropfolder = OpenContentUploadPathUtils.ResolveCropFolderOverride(module, cropData.cropfolder, cropfolder);
                cropfolder = OpenContentUploadPathUtils.EnsureSecureCropDestinationPath(
                    cropfolder,
                    moduleId,
                    sourceIsSecure,
                    OpenContentUploadPathUtils.GetDefaultUploadFolder(moduleId, true, UploadFolderKind.Cropped));
                if (!OpenContentUploadPathUtils.IsAllowedUploadPath(cropfolder, moduleId, allowUserFolderPaths: false))
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "Invalid crop folder.");
                }

                var userFolder = OpenContentUploadPathUtils.GetOrCreateModuleUploadFolder(
                    folderManager,
                    PortalSettings.PortalId,
                    cropfolder,
                    sourceIsSecure,
                    module,
                    PortalSettings,
                    null);
                if (userFolder == null)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "Invalid crop folder.");
                }

                string newFilename = Path.GetFileNameWithoutExtension(file.FileName) + "-" + cropData.id + Path.GetExtension(file.FileName);
                bool centerCrop = cropData.crop.x < 0 && cropData.crop.y < 0;
                int? resizeWidth = cropData.resize != null ? (int?)cropData.resize.width : null;
                int? resizeHeight = cropData.resize != null ? (int?)cropData.resize.height : null;

                using (var image = Image.FromFile(file.PhysicalPath))
                {
                    string dimensionError;
                    int outWidth;
                    int outHeight;
                    if (!OpenContentUploadPathUtils.TryValidateCropOutputDimensions(
                            image.Width,
                            image.Height,
                            cropData.crop.x,
                            cropData.crop.y,
                            cropData.crop.width,
                            cropData.crop.height,
                            resizeWidth,
                            resizeHeight,
                            centerCrop,
                            out outWidth,
                            out outHeight,
                            out dimensionError))
                    {
                        return Request.CreateResponse(HttpStatusCode.BadRequest, dimensionError);
                    }

                    Image imageCropped = null;
                    try
                    {
                        if (centerCrop)
                        {
                            int left = 0;
                            int top = 0;
                            int width = 0;
                            int height = 0;
                            imageCropped = ImageHelper.SaveCroppedImage(image, cropData.crop.width, cropData.crop.height, out left, out top, out width, out height);
                            res.crop.x = left;
                            res.crop.y = top;
                            res.crop.width = width;
                            res.crop.height = height;
                        }
                        else
                        {
                            imageCropped = ImageHelper.Crop(image, cropData.crop.x, cropData.crop.y, cropData.crop.width, cropData.crop.height);
                            if (cropData.resize != null && cropData.resize.width > 0 && cropData.resize.height > 0)
                            {
                                var resized = ImageHelper.Resize(imageCropped, cropData.resize.width, cropData.resize.height);
                                DisposeCroppedImageIfNotSource(image, imageCropped);
                                imageCropped = resized;
                            }
                        }

                        var imgFormat = GetCropImageFormat(file);
                        using (var content = new MemoryStream())
                        {
                            imageCropped.Save(content, imgFormat);
                            content.Position = 0;
                            var newFile = fileManager.AddFile(userFolder, newFilename, content, true);
                            fs = new FilesStatus()
                            {
                                success = true,
                                name = newFile.FileName,
                                extension = newFile.Extension,
                                type = newFile.ContentType,
                                size = newFile.Size,
                                progress = "1.0",
                                url = FileManager.Instance.GetUrl(newFile),
                                message = "success",
                                id = newFile.FileId,
                            };
                            res.url = fs.url.RemoveCachebuster();
                        }
                    }
                    finally
                    {
                        DisposeCroppedImageIfNotSource(image, imageCropped);
                    }
                }

                return Request.CreateResponse(HttpStatusCode.OK, res);
            }
            catch (Exception exc)
            {
                Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.View)]
        [HttpPost]
        public HttpResponseMessage CropImages(CroppersDTO cropData)
        {
            var module = OpenContentModuleConfig.Create(ActiveModule, PortalSettings);
            var manifest = module.Settings.Template.Manifest;
            if (!DnnPermissionsUtils.HasEditPermissions(module, manifest.GetEditRole(), manifest.GetEditRoleAllItems(), module.UserId, isCreate: true))
            {
                return Request.CreateResponse(HttpStatusCode.Unauthorized);
            }

            try
            {
                if (cropData?.croppers == null || cropData.croppers.Count == 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "No croppers specified.");
                }

                if (cropData.croppers.Count > OpenContentUploadPathUtils.MaxCroppersPerRequest)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "Too many croppers in request.");
                }

                var res = new CroppersResultDTO();
                var folderManager = FolderManager.Instance;
                var fileManager = FileManager.Instance;
                int moduleId = module.DataModule.ModuleId;
                var file = ResolveCropSourceFile(fileManager, cropData.url);
                if (file == null)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "Invalid image.");
                }

                bool sourceIsSecure;
                IFolderInfo sourceFolder;
                if (!OpenContentUploadPathUtils.TryAuthorizeCropSource(file, module, PortalSettings, folderManager, null, out sourceFolder, out sourceIsSecure))
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized);
                }

                string cropfolder = OpenContentUploadPathUtils.GetDefaultUploadFolder(moduleId, sourceIsSecure, UploadFolderKind.ModuleFiles);
                cropfolder = OpenContentUploadPathUtils.ResolveCropFolderOverride(module, cropData.cropfolder, cropfolder);
                cropfolder = OpenContentUploadPathUtils.EnsureSecureCropDestinationPath(
                    cropfolder,
                    moduleId,
                    sourceIsSecure,
                    OpenContentUploadPathUtils.GetDefaultUploadFolder(moduleId, true, UploadFolderKind.ModuleFiles));
                if (!OpenContentUploadPathUtils.IsAllowedUploadPath(cropfolder, moduleId, allowUserFolderPaths: false))
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "Invalid crop folder.");
                }

                var userFolder = OpenContentUploadPathUtils.GetOrCreateModuleUploadFolder(
                    folderManager,
                    PortalSettings.PortalId,
                    cropfolder,
                    sourceIsSecure,
                    module,
                    PortalSettings,
                    null);
                if (userFolder == null)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "Invalid crop folder.");
                }

                using (var image = Image.FromFile(file.PhysicalPath))
                {
                    foreach (var cropper in cropData.croppers)
                    {
                        string key = cropper.Key;
                        var resizeInfo = cropper.Value;
                        CropDTO cropInfo = null;
                        if (cropData.cropdata != null && cropData.cropdata.ContainsKey(key))
                        {
                            cropInfo = cropData.cropdata[key].cropper;
                        }

                        bool centerCrop = cropInfo == null || cropInfo.x < 0 || cropInfo.y < 0;
                        int cropX = cropInfo?.x ?? -1;
                        int cropY = cropInfo?.y ?? -1;
                        int cropWidth = cropInfo?.width ?? resizeInfo.width;
                        int cropHeight = cropInfo?.height ?? resizeInfo.height;
                        string dimensionError;
                        int outWidth;
                        int outHeight;
                        if (!OpenContentUploadPathUtils.TryValidateCropOutputDimensions(
                                image.Width,
                                image.Height,
                                cropX,
                                cropY,
                                cropWidth,
                                cropHeight,
                                resizeInfo?.width,
                                resizeInfo?.height,
                                centerCrop,
                                out outWidth,
                                out outHeight,
                                out dimensionError))
                        {
                            return Request.CreateResponse(HttpStatusCode.BadRequest, dimensionError);
                        }
                    }

                    foreach (var cropper in cropData.croppers)
                    {
                        string key = cropper.Key;
                        string newFilename = Path.GetFileNameWithoutExtension(file.FileName) + "-" + key + Path.GetExtension(file.FileName);
                        var resizeInfo = cropper.Value;
                        CropDTO cropInfo = null;
                        if (cropData.cropdata != null && cropData.cropdata.ContainsKey(key))
                        {
                            cropInfo = cropData.cropdata[key].cropper;
                        }
                        var cropResult = CropFile(image, file, newFilename, cropInfo, resizeInfo, userFolder);
                        if (cropResult == null)
                        {
                            return Request.CreateResponse(HttpStatusCode.BadRequest, "Crop failed.");
                        }

                        res.cropdata.Add(key, cropResult);
                    }
                }

                return Request.CreateResponse(HttpStatusCode.OK, res);
            }
            catch (Exception exc)
            {
                Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        private IFileInfo ResolveCropSourceFile(IFileManager fileManager, string imageUrl)
        {
            if (fileManager == null || string.IsNullOrEmpty(imageUrl))
                return null;

            string rawImageUrl = imageUrl;
            if (rawImageUrl.IndexOf('?') > 0)
            {
                rawImageUrl = rawImageUrl.Substring(0, rawImageUrl.IndexOf('?'));
            }
            rawImageUrl = rawImageUrl.Replace(PortalSettings.HomeDirectory, "");
            return fileManager.GetFile(ActiveModule.PortalID, rawImageUrl);
        }

        private static ImageFormat GetCropImageFormat(IFileInfo file)
        {
            ImageFormat imgFormat = ImageFormat.Bmp;
            if (file.Extension.ToLowerInvariant() == "png")
            {
                imgFormat = ImageFormat.Png;
            }
            else if (file.Extension.ToLowerInvariant() == "gif")
            {
                imgFormat = ImageFormat.Gif;
            }
            else if (file.Extension.ToLowerInvariant() == "jpg" || file.Extension.ToLowerInvariant() == "jpeg")
            {
                imgFormat = ImageFormat.Jpeg;
            }

            return imgFormat;
        }

        private static void DisposeCroppedImageIfNotSource(Image source, Image imageCropped)
        {
            if (imageCropped != null && !ReferenceEquals(imageCropped, source))
            {
                imageCropped.Dispose();
            }
        }

        private CropResizeResultDTO CropFile(Image source, IFileInfo file, string newFilename, CropDTO crop, ResizeDTO resize, IFolderInfo userFolder)
        {
            var cropresult = new CropResizeResultDTO();
            if (crop != null)
            {
                cropresult.crop = crop;
            }
            else
            {
                cropresult.crop = new CropDTO();
            }

            var fileManager = FileManager.Instance;
            Image imageCropped = null;
            try
            {
                if (crop == null || crop.x < 0 || crop.y < 0)
                {
                    int left = 0;
                    int top = 0;
                    int width = 0;
                    int height = 0;
                    imageCropped = ImageHelper.SaveCroppedImage(source, resize.width, resize.height, out left, out top, out width, out height);
                    cropresult.crop.x = left;
                    cropresult.crop.y = top;
                    cropresult.crop.width = width;
                    cropresult.crop.height = height;
                }
                else if (crop.width > 0 && crop.height > 0)
                {
                    imageCropped = ImageHelper.Crop(source, crop.x, crop.y, crop.width, crop.height);
                    if (resize != null && resize.width > 0 && resize.height > 0)
                    {
                        var resized = ImageHelper.Resize(imageCropped, resize.width, resize.height);
                        DisposeCroppedImageIfNotSource(source, imageCropped);
                        imageCropped = resized;
                    }
                }

                if (imageCropped == null)
                {
                    return null;
                }

                var imgFormat = GetCropImageFormat(file);
                using (var content = new MemoryStream())
                {
                    imageCropped.Save(content, imgFormat);
                    content.Position = 0;
                    var newFile = fileManager.AddFile(userFolder, newFilename, content, true);
                    cropresult.url = newFile.ToUrl();
                    return cropresult;
                }
            }
            finally
            {
                DisposeCroppedImageIfNotSource(source, imageCropped);
            }
        }


        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.Edit)]
        [HttpPost]
        public HttpResponseMessage DownloadFile(FileDTO req)
        {
            var module = OpenContentModuleConfig.Create(ActiveModule, PortalSettings);
            try
            {
                var folderManager = FolderManager.Instance;
                var fileManager = FileManager.Instance;
                string RawImageUrl = req.url;
                if (RawImageUrl.IndexOf('?') > 0)
                {
                    RawImageUrl = RawImageUrl.Substring(0, RawImageUrl.IndexOf('?'));
                }
                RawImageUrl = RawImageUrl.Replace(PortalSettings.HomeDirectory, "");
                var file = fileManager.GetFile(ActiveModule.PortalID, RawImageUrl);
                string uploadfolder = OpenContentUploadPathUtils.ResolveUploadFolder(
                    module,
                    PortalSettings,
                    folderManager,
                    req.uploadfolder,
                    false,
                    null,
                    null,
                    UploadFolderKind.ModuleFiles);
                if (!OpenContentUploadPathUtils.IsAllowedUploadPath(module, PortalSettings, folderManager, uploadfolder, true, null))
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "Invalid upload folder.");
                }

                var userFolder = folderManager.GetFolder(PortalSettings.PortalId, uploadfolder);
                if (userFolder == null)
                {
                    userFolder = folderManager.AddFolder(PortalSettings.PortalId, uploadfolder);
                }
                var urlPath = GetUrlPathWithoutQuery(req.url);
                string fileName = FileUploadController.CleanUpFileName(Path.GetFileName(urlPath));
                if (file == null && req.url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    byte[] imageBytes;
                    string suggestedExtension;
                    string downloadError;
                    if (!SafeRemoteImageDownload.TryDownload(
                            req.url,
                            Logger,
                            out imageBytes,
                            out suggestedExtension,
                            out downloadError))
                    {
                        return CreateDownloadFileError(downloadError ?? SafeRemoteImageDownload.DownloadFailedMessage);
                    }

                    string baseFileName = Path.GetFileNameWithoutExtension(urlPath);
                    if (string.IsNullOrEmpty(baseFileName))
                    {
                        baseFileName = "image";
                    }

                    string extension = Path.GetExtension(urlPath);
                    if (string.IsNullOrEmpty(extension))
                    {
                        extension = suggestedExtension;
                    }

                    fileName = FileUploadController.CleanUpFileName(baseFileName + extension);
                    if (!IsAllowedDownloadFileName(fileName))
                    {
                        fileName = FileUploadController.CleanUpFileName(baseFileName + suggestedExtension);
                        if (!IsAllowedDownloadFileName(fileName))
                        {
                            return CreateDownloadFileError(SafeRemoteImageDownload.DownloadFailedMessage);
                        }
                    }

                    int suffix = 0;
                    var fileInfo = fileManager.GetFile(userFolder, fileName);
                    while (fileInfo != null)
                    {
                        suffix++;
                        var stampedName = Path.GetFileNameWithoutExtension(fileName) + "-" + suffix + Path.GetExtension(fileName);
                        fileName = FileUploadController.CleanUpFileName(stampedName);
                        fileInfo = fileManager.GetFile(userFolder, fileName);
                    }

                    using (var stream = new MemoryStream(imageBytes))
                    {
                        file = fileManager.AddFile(userFolder, fileName, stream, true);
                    }
                }
                else if (file == null && req.url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                {
                    return CreateDownloadFileError(SafeRemoteImageDownload.UrlNotAllowedMessage);
                }

                if (file == null)
                {
                    return CreateDownloadFileError(SafeRemoteImageDownload.DownloadFailedMessage);
                }

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    url = file.ToUrl(),
                    id = file.FileId,
                    error = ""
                });
            }
            catch (Exception exc)
            {
                Logger.Error(exc);
                return CreateDownloadFileError(SafeRemoteImageDownload.DownloadFailedMessage);
            }
        }

        private HttpResponseMessage CreateDownloadFileError(string message)
        {
            return Request.CreateResponse(HttpStatusCode.OK, new
            {
                url = "",
                id = -1,
                error = message
            });
        }

        private static string GetUrlPathWithoutQuery(string url)
        {
            if (string.IsNullOrEmpty(url))
            {
                return url;
            }

            var path = url;
            var queryIdx = path.IndexOf('?');
            if (queryIdx >= 0)
            {
                path = path.Substring(0, queryIdx);
            }

            var fragmentIdx = path.IndexOf('#');
            if (fragmentIdx >= 0)
            {
                path = path.Substring(0, fragmentIdx);
            }

            return path;
        }

        private static bool IsAllowedDownloadFileName(string fileName)
        {
            var extension = Path.GetExtension(fileName);
            return !string.IsNullOrEmpty(extension)
                   && Host.AllowedExtensionWhitelist.IsAllowedExtension(extension)
                   && !Regex.IsMatch(fileName, @"\..+;");
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.Edit)]
        [HttpGet]
        public HttpResponseMessage UsersLookup(string q, string role)
        {
            try
            {
                q += "%";
                int totalRecords = 0;
                var users = UserController.GetUsersByDisplayName(PortalSettings.PortalId, q, 0, 1000, ref totalRecords, false, false).Cast<UserInfo>();
                if (role != null)
                {
                    users = users.Where(u => u.Roles.Any(r => role.Contains(r)));
                }
                users = users.Where(u => u.IsSuperUser == false); // exclude the superUsers
                var res = users.Select(u => new { value = u.UserID.ToString(), text = u.DisplayName });
                return Request.CreateResponse(HttpStatusCode.OK, res);
            }
            catch (Exception exc)
            {
                Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.Edit)]
        [HttpGet]
        public HttpResponseMessage UsersLookup(string q, string[] roles)
        {
            try
            {
                q += "%";
                int totalRecords = 0;
                var users = UserController.GetUsersByDisplayName(PortalSettings.PortalId, q, 0, 1000, ref totalRecords, false, false).Cast<UserInfo>();
                if (roles != null)
                {
                    users = users.Where(u => u.Roles.Any(r => roles.Contains(r)));
                }
                users = users.Where(u => u.IsSuperUser == false); // exclude the superUsers
                var res = users.Select(u => new { value = u.UserID.ToString(), text = u.DisplayName });
                return Request.CreateResponse(HttpStatusCode.OK, res);
            }
            catch (Exception exc)
            {
                Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.Edit)]
        [HttpGet]
        public HttpResponseMessage UsersLookup(string q, string role, int pageIndex, int pageSize)
        {
            try
            {
                q += "%";
                int totalRecords = 0;
                IEnumerable<UserInfo> users;
                if (string.IsNullOrEmpty(role))
                {
                    users = UserController.GetUsersByDisplayName(PortalSettings.PortalId, q, pageIndex - 1, pageSize, ref totalRecords, false, false).Cast<UserInfo>();
                }
                else
                {
                    users = UserController.GetUsersByDisplayName(PortalSettings.PortalId, q, 0, 100000, ref totalRecords, false, false).Cast<UserInfo>();
                    users = users.Where(u => u.Roles.Any(r => r == role));
                    if (pageIndex > 0 && pageSize > 0)
                    {
                        users = users.Skip((pageIndex - 1) * pageSize).Take(pageSize);
                    }
                }
                var res = users.Select(u => new { id = u.UserID.ToString(), text = u.DisplayName });
                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    items = res,
                    total = totalRecords,
                    pageIndex,
                    pageSize
                });
            }
            catch (Exception exc)
            {
                Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }

        [ValidateAntiForgeryToken]
        [DnnModuleAuthorize(AccessLevel = SecurityAccessLevel.Edit)]
        [HttpGet]
        public HttpResponseMessage GetUserInfo(int userid)
        {
            try
            {
                var user = UserController.GetUserById(PortalSettings.PortalId, userid);
                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    id = user.UserID.ToString(),
                    text = user.DisplayName
                });
            }
            catch (Exception exc)
            {
                Logger.Error(exc);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, exc);
            }
        }
        public class FileDTO
        {
            public string uploadfolder { get; set; }
            public string url { get; set; }

            public string error { get; set; }
        }

        public class CroppersDTO
        {
            public Dictionary<string, CroppperDTO> cropdata { get; set; }
            public Dictionary<string, ResizeDTO> croppers { get; set; }
            public string cropfolder { get; set; }
            public string url { get; set; }
        }

        public class CroppersResultDTO
        {
            public CroppersResultDTO()
            {
                cropdata = new Dictionary<string, CropResizeResultDTO>();
            }
            public Dictionary<string, CropResizeResultDTO> cropdata { get; set; }
            public string url { get; set; }
        }

        public class CropResizeDTO
        {
            public string id { get; set; }
            public string url { get; set; }
            public CropDTO crop { get; set; }
            public ResizeDTO resize { get; set; }
            public string cropfolder { get; set; }
            public string itemKey { get; set; }
        }
        public class CropResizeResultDTO
        {
            public string url { get; set; }
            public CropDTO crop { get; set; }
        }

        public class CroppperDTO
        {
            public string url { get; set; }
            public CropDTO cropper { get; set; }
        }
        public class CropDTO
        {
            public int x { get; set; }
            public int y { get; set; }
            public int width { get; set; }
            public int height { get; set; }
            public int rotate { get; set; }
        }
        public class ResizeDTO
        {
            public int width { get; set; }
            public int height { get; set; }
        }
    }
}

