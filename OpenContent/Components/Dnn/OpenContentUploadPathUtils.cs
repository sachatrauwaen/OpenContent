using System;
using System.Linq;
using DotNetNuke.Entities.Portals;
using DotNetNuke.Entities.Users;
using DotNetNuke.Services.FileSystem;

namespace Satrabel.OpenContent.Components.Dnn
{
    public static class OpenContentUploadPathUtils
    {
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
            int itemUserId)
        {
            int moduleId = module.DataModule.ModuleId;
            string safeItemKey = SanitizeItemKey(itemKey);
            bool appendKeyOnDefault = module.Settings.Manifest.DeleteFiles && !string.IsNullOrEmpty(safeItemKey);

            if (string.IsNullOrWhiteSpace(requestedFolder))
            {
                string path = GetDefaultFolder(moduleId, secure, UploadFolderKind.ModuleFiles);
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
                itemUserId,
                UploadFolderKind.ModuleFiles);
        }

        public static bool TryGetExistingAllowedFolder(
            IFolderManager folderManager,
            int portalId,
            int moduleId,
            string rawPath,
            out IFolderInfo folder)
        {
            folder = null;
            string path;
            if (!TryNormalizeFolderPath(rawPath ?? string.Empty, out path))
                return false;

            if (!IsAllowedUploadPath(path, moduleId, allowUserFolderPaths: true))
                return false;

            folder = folderManager.GetFolder(portalId, path.TrimEnd('/'));
            return folder != null;
        }

        public static bool IsAllowedUploadPath(string folderPath, int moduleId, bool allowUserFolderPaths)
        {
            string path;
            if (!TryNormalizeFolderPath(folderPath, out path))
                return false;

            path = path.TrimEnd('/') + "/";

            if (allowUserFolderPaths && path.StartsWith("Users/", StringComparison.OrdinalIgnoreCase))
                return true;

            string[] allowedPrefixes =
            {
                "OpenContent/FormFiles/" + moduleId + "/",
                "OpenContent/Files/" + moduleId + "/",
                "OpenContent/Secure/Files/" + moduleId + "/",
                "OpenContent/Cropped/" + moduleId + "/",
                "OpenContent/Secure/Cropped/" + moduleId + "/",
                "OpenContent/Files/",
                "OpenContent/Secure/Files/",
                "OpenContent/Cropped/",
                "OpenContent/Secure/Cropped/",
                "OpenContent/FormFiles/",
            };

            return allowedPrefixes.Any(prefix => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }

        public static string ResolveUploadFolder(
            OpenContentModuleConfig module,
            PortalSettings portalSettings,
            IFolderManager folderManager,
            string requestedFolder,
            bool secure,
            string itemKey,
            int itemUserId,
            UploadFolderKind kind)
        {
            int moduleId = module.DataModule.ModuleId;
            string defaultFolder = GetDefaultFolder(moduleId, secure, kind);
            string safeItemKey = SanitizeItemKey(itemKey);

            if (string.IsNullOrWhiteSpace(requestedFolder))
                return AppendItemKey(defaultFolder, safeItemKey);

            string folder;
            if (!TryNormalizeFolderPath(requestedFolder, out folder))
                return AppendItemKey(defaultFolder, safeItemKey);

            folder = ApplyFolderTokens(folder, portalSettings, folderManager, itemUserId);

            if (!IsAllowedUploadPath(folder, moduleId, allowUserFolderPaths: true))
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
            PortalSettings portalSettings,
            IFolderManager folderManager,
            int itemUserId)
        {
            if (folder.Contains("[USERFOLDER]") && portalSettings.UserId > -1)
            {
                var userFolder = folderManager.GetUserFolder(portalSettings.UserInfo).FolderPath.TrimEnd('/');
                folder = folder.Replace("[USERFOLDER]", userFolder);
            }

            if (folder.Contains("[ITEMUSERFOLDER]") && itemUserId > 0)
            {
                var user = UserController.GetUserById(portalSettings.PortalId, itemUserId);
                if (user != null)
                {
                    var userFolder = folderManager.GetUserFolder(user).FolderPath.TrimEnd('/');
                    folder = folder.Replace("[ITEMUSERFOLDER]", userFolder);
                }
            }

            return folder;
        }

        private static string GetDefaultFolder(int moduleId, bool secure, UploadFolderKind kind)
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

        private static string AppendItemKey(string folder, string itemKey)
        {
            if (string.IsNullOrEmpty(itemKey))
                return folder;

            return folder.TrimEnd('/') + "/" + itemKey;
        }
    }

    public enum UploadFolderKind
    {
        ModuleFiles,
        Form,
        Cropped
    }
}