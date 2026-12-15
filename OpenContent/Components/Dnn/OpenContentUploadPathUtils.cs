using System;
using System.Collections.Generic;
using System.Linq;
using DotNetNuke.Entities.Portals;
using DotNetNuke.Entities.Users;
using DotNetNuke.Security.Permissions;
using DotNetNuke.Services.FileSystem;
using Satrabel.OpenContent.Components.Datasource;
using Satrabel.OpenContent.Components;
using Satrabel.OpenContent.Components.Manifest;

namespace Satrabel.OpenContent.Components.Dnn
{
    public static class OpenContentUploadPathUtils
    {
        public const int MaxCropOutputDimension = 4000;
        public const int MaxCroppersPerRequest = 20;

        public static string SanitizeItemKey(string itemKey)
        {
            if (string.IsNullOrEmpty(itemKey))
                return null;

            if (itemKey.Any(c => c == '.' || c == '/' || c == '\\' || c == ':' || c == '%'))
                return null;

            return itemKey;
        }

        public static bool TryNormalizeFolderPath(string rawPath, out string normalized)
        {
            normalized = null;
            if (string.IsNullOrWhiteSpace(rawPath))
                return false;

            normalized = rawPath.Trim().Replace('\\', '/').Trim('/');
            if (normalized.Length == 0)
                return false;

            if (normalized.StartsWith("/", StringComparison.Ordinal)
                || normalized.IndexOf("..", StringComparison.Ordinal) >= 0
                || normalized.IndexOf("//", StringComparison.Ordinal) >= 0
                || normalized.IndexOf(':') >= 0)
                return false;

            return true;
        }

        /// <summary>
        /// Resolves a folder for file/image browse (lookup) APIs — same rules as uploads, preserves DeleteFiles itemKey behavior.
        /// </summary>
        public static string ResolveBrowseFolder(
            OpenContentModuleConfig module,
            PortalSettings portalSettings,
            IFolderManager folderManager,
            string requestedFolder,
            bool secure,
            string itemKey,
            string itemId)
        {
            int moduleId = module.DataModule.ModuleId;
            string safeItemKey = SanitizeItemKey(itemKey);
            bool appendKeyOnDefault = module.Settings.Manifest.DeleteFiles && !string.IsNullOrEmpty(safeItemKey);

            if (string.IsNullOrWhiteSpace(requestedFolder))
            {
                string path = GetDefaultUploadFolder(moduleId, secure, UploadFolderKind.ModuleFiles);
                if (appendKeyOnDefault)
                    path = AppendItemKey(path, safeItemKey);
                return path;
            }

            string keyForCustom = module.Settings.Manifest.DeleteFiles ? itemKey : null;
            return ResolveUploadFolder(
                module,
                portalSettings,
                folderManager,
                requestedFolder,
                secure,
                keyForCustom,
                itemId,
                UploadFolderKind.ModuleFiles);
        }

        public static bool TryGetExistingAllowedFolder(
            IFolderManager folderManager,
            OpenContentModuleConfig module,
            PortalSettings portalSettings,
            string rawPath,
            string itemId,
            out IFolderInfo folder)
        {
            folder = null;
            string path;
            if (!TryNormalizeFolderPath(rawPath ?? string.Empty, out path))
                return false;

            var allowedUserPaths = GetAllowedUserFolderPaths(module, portalSettings, folderManager, itemId);
            if (!IsAllowedUploadPath(path, module.DataModule.ModuleId, true, allowedUserPaths))
                return false;

            folder = folderManager.GetFolder(portalSettings.PortalId, path.TrimEnd('/'));
            return folder != null;
        }

        public static bool IsAllowedUploadPath(
            OpenContentModuleConfig module,
            PortalSettings portalSettings,
            IFolderManager folderManager,
            string folderPath,
            bool allowUserFolderPaths,
            string itemId)
        {
            IEnumerable<string> allowedUserPaths = allowUserFolderPaths
                ? GetAllowedUserFolderPaths(module, portalSettings, folderManager, itemId)
                : null;
            return IsAllowedUploadPath(folderPath, module.DataModule.ModuleId, allowUserFolderPaths, allowedUserPaths);
        }

        public static bool IsAllowedUploadPath(string folderPath, int moduleId, bool allowUserFolderPaths)
        {
            return IsAllowedUploadPath(folderPath, moduleId, allowUserFolderPaths, null);
        }

        public static bool IsAllowedUploadPath(
            string folderPath,
            int moduleId,
            bool allowUserFolderPaths,
            IEnumerable<string> allowedUserFolderPaths)
        {
            string path;
            if (!TryNormalizeFolderPath(folderPath, out path))
                return false;

            string pathWithSlash = path.TrimEnd('/') + "/";

            if (allowUserFolderPaths && allowedUserFolderPaths != null)
            {
                foreach (var userFolder in allowedUserFolderPaths)
                {
                    if (string.IsNullOrEmpty(userFolder))
                        continue;

                    var prefix = userFolder.TrimEnd('/');
                    if (path.Equals(prefix, StringComparison.OrdinalIgnoreCase)
                        || pathWithSlash.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }

            string[] allowedPrefixes =
            {
                "OpenContent/Files/" + moduleId + "/",
                "OpenContent/Secure/Files/" + moduleId + "/",
                "OpenContent/Cropped/" + moduleId + "/",
                "OpenContent/Secure/Cropped/" + moduleId + "/",
            };

            return allowedPrefixes.Any(prefix => pathWithSlash.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }

        public static IEnumerable<string> GetAllowedUserFolderPaths(
            OpenContentModuleConfig module,
            PortalSettings portalSettings,
            IFolderManager folderManager,
            string itemId)
        {
            var paths = new List<string>();
            var current = GetCurrentUserFolderPath(portalSettings, folderManager);
            if (!string.IsNullOrEmpty(current))
                paths.Add(current);

            int? ownerUserId = TryGetAuthorizedItemOwnerUserId(module, portalSettings, itemId);
            if (ownerUserId.HasValue && ownerUserId.Value > 0)
            {
                var owner = UserController.GetUserById(portalSettings.PortalId, ownerUserId.Value);
                if (owner != null)
                {
                    var ownerPath = folderManager.GetUserFolder(owner).FolderPath.TrimEnd('/');
                    if (!paths.Any(p => p.Equals(ownerPath, StringComparison.OrdinalIgnoreCase)))
                        paths.Add(ownerPath);
                }
            }

            return paths;
        }

        public static string GetCurrentUserFolderPath(PortalSettings portalSettings, IFolderManager folderManager)
        {
            if (portalSettings == null || folderManager == null || portalSettings.UserId <= -1)
                return null;

            return folderManager.GetUserFolder(portalSettings.UserInfo).FolderPath.TrimEnd('/');
        }

        public static int? TryGetAuthorizedItemOwnerUserId(
            OpenContentModuleConfig module,
            PortalSettings portalSettings,
            string itemId)
        {
            if (module == null || portalSettings == null)
                return null;

            try
            {
                var manifest = module.Settings.Template.Manifest;
                IDataSource ds = DataSourceManager.GetDataSource(manifest.DataSource);
                var dsContext = OpenContentUtils.CreateDataContext(module, portalSettings.UserId);
                IDataItem dsItem;

                if (module.IsListMode())
                {
                    if (string.IsNullOrEmpty(itemId) || itemId == "-1")
                        return null;
                    dsItem = ds.Get(dsContext, itemId);
                }
                else
                {
                    dsContext.Single = true;
                    dsItem = ds.Get(dsContext, null);
                }

                if (dsItem == null)
                    return null;

                int createdByUserId = dsItem.CreatedByUserId;
                if (!DnnPermissionsUtils.HasEditPermissions(module, manifest.GetEditRole(), manifest.GetEditRoleAllItems(), createdByUserId))
                    return null;

                return createdByUserId;
            }
            catch
            {
                return null;
            }
        }

        public static string ResolveUploadFolder(
            OpenContentModuleConfig module,
            PortalSettings portalSettings,
            IFolderManager folderManager,
            string requestedFolder,
            bool secure,
            string itemKey,
            string itemId,
            UploadFolderKind kind)
        {
            int moduleId = module.DataModule.ModuleId;
            string defaultFolder = GetDefaultUploadFolder(moduleId, secure, kind);
            string safeItemKey = SanitizeItemKey(itemKey);

            if (string.IsNullOrWhiteSpace(requestedFolder))
                return AppendItemKey(defaultFolder, safeItemKey);

            string folder;
            if (!TryNormalizeFolderPath(requestedFolder, out folder))
                return AppendItemKey(defaultFolder, safeItemKey);

            folder = ApplyFolderTokens(folder, module, portalSettings, folderManager, itemId);

            var allowedUserPaths = GetAllowedUserFolderPaths(module, portalSettings, folderManager, itemId);
            if (!IsAllowedUploadPath(folder, moduleId, true, allowedUserPaths))
                return AppendItemKey(defaultFolder, safeItemKey);

            return AppendItemKey(folder, safeItemKey);
        }

        public static string ResolveCropFolderOverride(
            OpenContentModuleConfig module,
            string cropFolder,
            string fallbackFolder)
        {
            int moduleId = module.DataModule.ModuleId;

            if (string.IsNullOrWhiteSpace(cropFolder))
                return fallbackFolder;

            string folder;
            if (!TryNormalizeFolderPath(cropFolder, out folder))
                return fallbackFolder;

            return IsAllowedUploadPath(folder, moduleId, allowUserFolderPaths: false)
                ? folder
                : fallbackFolder;
        }

        private static string ApplyFolderTokens(
            string folder,
            OpenContentModuleConfig module,
            PortalSettings portalSettings,
            IFolderManager folderManager,
            string itemId)
        {
            if (folder.Contains("[USERFOLDER]") && portalSettings.UserId > -1)
            {
                var userFolder = folderManager.GetUserFolder(portalSettings.UserInfo).FolderPath.TrimEnd('/');
                folder = folder.Replace("[USERFOLDER]", userFolder);
            }

            if (folder.Contains("[ITEMUSERFOLDER]"))
            {
                int? ownerUserId = TryGetAuthorizedItemOwnerUserId(module, portalSettings, itemId);
                if (ownerUserId.HasValue && ownerUserId.Value > 0)
                {
                    var user = UserController.GetUserById(portalSettings.PortalId, ownerUserId.Value);
                    if (user != null)
                    {
                        var userFolder = folderManager.GetUserFolder(user).FolderPath.TrimEnd('/');
                        folder = folder.Replace("[ITEMUSERFOLDER]", userFolder);
                    }
                }
            }

            return folder;
        }

        public static string GetDefaultUploadFolder(int moduleId, bool secure, UploadFolderKind kind)
        {
            switch (kind)
            {
                case UploadFolderKind.Form:
                    return "OpenContent/FormFiles/" + moduleId;
                case UploadFolderKind.Cropped:
                    return "OpenContent/" + (secure ? "Secure/" : "") + "Cropped/" + moduleId;
                default:
                    return "OpenContent/" + (secure ? "Secure/" : "") + "Files/" + moduleId;
            }
        }

        public static bool IsFolderSecure(IFolderInfo folder, int portalId)
        {
            if (folder == null || portalId < 0)
                return false;

            string path;
            if (TryNormalizeFolderPath(folder.FolderPath, out path)
                && path.StartsWith("OpenContent/Secure/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var secureMapping = FolderMappingController.Instance.GetFolderMapping(portalId, "Secure");
            if (secureMapping == null)
                return false;

            return folder.FolderMappingID == secureMapping.FolderMappingID;
        }

        public static bool IsAllowedSecureCropDestinationPath(string folderPath, int moduleId)
        {
            string path;
            if (!TryNormalizeFolderPath(folderPath, out path))
                return false;

            string pathWithSlash = path.TrimEnd('/') + "/";
            string[] securePrefixes =
            {
                "OpenContent/Secure/Files/" + moduleId + "/",
                "OpenContent/Secure/Cropped/" + moduleId + "/",
            };

            return securePrefixes.Any(prefix => pathWithSlash.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }

        public static string EnsureSecureCropDestinationPath(
            string cropFolder,
            int moduleId,
            bool sourceIsSecure,
            string defaultSecureFolder)
        {
            if (!sourceIsSecure)
                return cropFolder;

            if (IsAllowedSecureCropDestinationPath(cropFolder, moduleId))
                return cropFolder;

            return defaultSecureFolder;
        }

        public static bool TryAuthorizeCropSource(
            IFileInfo file,
            OpenContentModuleConfig module,
            PortalSettings portalSettings,
            IFolderManager folderManager,
            string itemId,
            out IFolderInfo sourceFolder,
            out bool sourceIsSecure)
        {
            sourceFolder = null;
            sourceIsSecure = false;

            if (file == null || module == null || portalSettings == null || folderManager == null)
                return false;

            int portalId = portalSettings.PortalId;
            int moduleId = module.DataModule.ModuleId;
            if (moduleId <= 0 || portalId < 0)
                return false;

            if (file.PortalId != portalId)
                return false;

            sourceFolder = folderManager.GetFolder(file.FolderId);
            if (sourceFolder == null || sourceFolder.PortalID != portalId)
                return false;

            string path;
            if (!TryNormalizeFolderPath(sourceFolder.FolderPath, out path))
                return false;

            var allowedUserPaths = GetAllowedUserFolderPaths(module, portalSettings, folderManager, itemId);
            if (!IsAllowedUploadPath(path, moduleId, true, allowedUserPaths))
                return false;

            var folderInfo = sourceFolder as FolderInfo;
            if (folderInfo == null || !FolderPermissionController.CanViewFolder(folderInfo))
                return false;

            sourceIsSecure = IsFolderSecure(sourceFolder, portalId);
            return true;
        }

        public static IFolderInfo GetOrCreateModuleUploadFolder(
            IFolderManager folderManager,
            int portalId,
            string folderPath,
            bool secure,
            OpenContentModuleConfig module = null,
            PortalSettings portalSettings = null,
            string itemId = null)
        {
            if (folderManager == null || portalId < 0 || string.IsNullOrWhiteSpace(folderPath))
                return null;

            IFolderInfo result = secure
                ? GetOrCreateSecureFolder(folderManager, portalId, folderPath, module, portalSettings, itemId)
                : GetOrCreateStandardModuleFolder(folderManager, portalId, folderPath, module, portalSettings, itemId);

            if (result != null && module != null && portalSettings != null
                && !CanWriteModuleUploadFolder(result, module, portalSettings, folderManager, itemId))
                return null;

            return result;
        }

        private static IFolderInfo GetOrCreateStandardModuleFolder(
            IFolderManager folderManager,
            int portalId,
            string folderPath,
            OpenContentModuleConfig module,
            PortalSettings portalSettings,
            string itemId)
        {
            string path;
            if (!TryNormalizeFolderPath(folderPath, out path))
                return null;

            IFolderInfo userFolder = folderManager.GetFolder(portalId, path);
            if (userFolder != null)
                return userFolder;

            string parentFolder = "";
            foreach (var segment in path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string segmentPath = (parentFolder + "/" + segment).Trim('/');
                var dnnFolder = folderManager.GetFolder(portalId, segmentPath);
                if (dnnFolder == null)
                {
                    string parentPath = string.IsNullOrEmpty(parentFolder) ? "" : parentFolder.Trim('/');
                    if (module != null && portalSettings != null && !CanCreateSubFolder(folderManager, portalId, parentPath))
                        return null;
                    folderManager.AddFolder(portalId, segmentPath);
                }
                parentFolder = segmentPath;
            }

            return folderManager.GetFolder(portalId, path);
        }

        public static bool IsCenterCropMode(int cropX, int cropY)
        {
            return cropX < 0 || cropY < 0;
        }

        public static bool TryValidateCropOutputDimensions(
            int sourceWidth,
            int sourceHeight,
            int cropX,
            int cropY,
            int cropWidth,
            int cropHeight,
            int? resizeWidth,
            int? resizeHeight,
            bool centerCropMode,
            out int outWidth,
            out int outHeight,
            out string error)
        {
            outWidth = 0;
            outHeight = 0;
            error = null;

            if (sourceWidth <= 0 || sourceHeight <= 0)
            {
                error = "Invalid source image dimensions.";
                return false;
            }

            if (centerCropMode)
            {
                if (resizeWidth.HasValue && resizeHeight.HasValue && resizeWidth.Value > 0 && resizeHeight.Value > 0)
                {
                    outWidth = resizeWidth.Value;
                    outHeight = resizeHeight.Value;
                }
                else
                {
                    outWidth = cropWidth;
                    outHeight = cropHeight;
                }
            }
            else
            {
                if (cropWidth <= 0 || cropHeight <= 0)
                {
                    error = "Invalid crop dimensions.";
                    return false;
                }

                if (cropX < 0 || cropY < 0
                    || cropX + cropWidth > sourceWidth
                    || cropY + cropHeight > sourceHeight)
                {
                    error = "Crop region is outside the source image.";
                    return false;
                }

                outWidth = cropWidth;
                outHeight = cropHeight;

                if (resizeWidth.HasValue && resizeHeight.HasValue && resizeWidth.Value > 0 && resizeHeight.Value > 0)
                {
                    outWidth = resizeWidth.Value;
                    outHeight = resizeHeight.Value;
                }
            }

            if (outWidth <= 0 || outHeight <= 0)
            {
                error = "Invalid output dimensions.";
                return false;
            }

            if (outWidth > MaxCropOutputDimension || outHeight > MaxCropOutputDimension)
            {
                error = "Output dimensions exceed the maximum allowed size.";
                return false;
            }

            if (outWidth > sourceWidth || outHeight > sourceHeight)
            {
                error = "Output dimensions cannot exceed the source image.";
                return false;
            }

            return true;
        }

        private static string AppendItemKey(string folder, string itemKey)
        {
            if (string.IsNullOrEmpty(itemKey))
                return folder;

            return folder.TrimEnd('/') + "/" + itemKey;
        }

        public static string GetFormSubmissionUploadFolder(int moduleId, string sessionId)
        {
            if (moduleId <= 0 || string.IsNullOrWhiteSpace(sessionId))
                return null;

            if (sessionId.Any(c => c == '/' || c == '\\' || c == '.' || c == ':'))
                return null;

            return "OpenContent/FormFiles/" + moduleId + "/" + sessionId.Trim();
        }

        public static IFolderInfo GetOrCreateSecureFolder(
            IFolderManager folderManager,
            int portalId,
            string folderPath,
            OpenContentModuleConfig module = null,
            PortalSettings portalSettings = null,
            string itemId = null)
        {
            if (folderManager == null || portalId < 0 || string.IsNullOrWhiteSpace(folderPath))
                return null;

            string path;
            if (!TryNormalizeFolderPath(folderPath, out path))
                return null;

            var existing = folderManager.GetFolder(portalId, path);
            if (existing != null)
                return existing;

            var folderMapping = FolderMappingController.Instance.GetFolderMapping(portalId, "Secure");
            string parentFolder = "";
            foreach (var segment in path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string segmentPath = (parentFolder + "/" + segment).Trim('/');
                var dnnFolder = folderManager.GetFolder(portalId, segmentPath);
                if (dnnFolder == null)
                {
                    string parentPath = string.IsNullOrEmpty(parentFolder) ? "" : parentFolder.Trim('/');
                    if (module != null && portalSettings != null && !CanCreateSubFolder(folderManager, portalId, parentPath))
                        return null;
                    folderManager.AddFolder(folderMapping, segmentPath);
                }
                parentFolder = segmentPath;
            }

            return folderManager.GetFolder(portalId, path);
        }

        public static bool IsFormSubmissionAttachment(IFileInfo file, int portalId, int moduleId)
        {
            if (file == null || moduleId <= 0 || portalId < 0)
                return false;

            var folder = FolderManager.Instance.GetFolder(file.FolderId);
            if (folder == null || folder.PortalID != portalId)
                return false;

            string path;
            if (!TryNormalizeFolderPath(folder.FolderPath, out path))
                return false;

            string requiredPrefix = "OpenContent/FormFiles/" + moduleId;
            return path.Equals(requiredPrefix, StringComparison.OrdinalIgnoreCase)
                   || path.StartsWith(requiredPrefix + "/", StringComparison.OrdinalIgnoreCase);
        }

        public static bool CanDeleteModuleUploadFile(
            IFileInfo file,
            OpenContentModuleConfig module,
            PortalSettings portalSettings,
            IFolderManager folderManager,
            string itemId)
        {
            if (file == null || module == null || portalSettings == null || folderManager == null)
                return false;

            int portalId = portalSettings.PortalId;
            int moduleId = module.DataModule.ModuleId;
            if (moduleId <= 0 || portalId < 0)
                return false;

            if (file.PortalId != portalId)
                return false;

            var folder = folderManager.GetFolder(file.FolderId);
            if (folder == null || folder.PortalID != portalId)
                return false;

            string path;
            if (!TryNormalizeFolderPath(folder.FolderPath, out path))
                return false;

            var allowedUserPaths = GetAllowedUserFolderPaths(module, portalSettings, folderManager, itemId);
            if (!IsAllowedUploadPath(path, moduleId, true, allowedUserPaths))
                return false;

            var folderInfo = folder as FolderInfo;
            if (folderInfo == null)
                return false;

            return FolderPermissionController.CanDeleteFolder(folderInfo);
        }

        public static bool CanWriteModuleUploadFolder(
            IFolderInfo folder,
            OpenContentModuleConfig module,
            PortalSettings portalSettings,
            IFolderManager folderManager,
            string itemId)
        {
            if (folder == null || module == null || portalSettings == null || folderManager == null)
                return false;

            int portalId = portalSettings.PortalId;
            int moduleId = module.DataModule.ModuleId;
            if (moduleId <= 0 || portalId < 0)
                return false;

            if (folder.PortalID != portalId)
                return false;

            string path;
            if (!TryNormalizeFolderPath(folder.FolderPath, out path))
                return false;

            var allowedUserPaths = GetAllowedUserFolderPaths(module, portalSettings, folderManager, itemId);
            if (!IsAllowedUploadPath(path, moduleId, true, allowedUserPaths))
                return false;

            var folderInfo = folder as FolderInfo;
            if (folderInfo == null)
                return false;

            return FolderPermissionController.CanAddFolder(folderInfo);
        }

        public static bool CanCreateSubFolder(IFolderManager folderManager, int portalId, string parentFolderPath)
        {
            if (folderManager == null || portalId < 0)
                return false;

            if (string.IsNullOrEmpty(parentFolderPath))
                return true;

            var parent = folderManager.GetFolder(portalId, parentFolderPath);
            if (parent == null)
                return false;

            var folderInfo = parent as FolderInfo;
            return folderInfo != null && FolderPermissionController.CanAddFolder(folderInfo);
        }
    }

    public enum UploadFolderKind
    {
        ModuleFiles,
        Form,
        Cropped
    }
}
