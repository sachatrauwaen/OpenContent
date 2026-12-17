using System;
using DotNetNuke.Common.Utilities;
using DotNetNuke.Entities.Modules;
using DotNetNuke.Security;
using DotNetNuke.Security.Permissions;
using Satrabel.OpenContent.Components.Datasource;
using Satrabel.OpenContent.Components.Manifest;

namespace Satrabel.OpenContent.Components.Dnn
{
    internal static class OpenContentCollectionAccess
    {
        internal static bool HasCollectionViewAccess(OpenContentModuleConfig module, string canonicalCollection)
        {
            if (module == null || string.IsNullOrEmpty(canonicalCollection))
                return false;

            var manifest = GetManifest(module);
            if (manifest == null)
                return false;

            var viewRole = manifest.GetCollectionViewRole(canonicalCollection);
            if (string.IsNullOrEmpty(viewRole))
                return true;

            if (module.IsInRole(viewRole))
                return true;

            if (module.ViewModule.HasEditRightsOnModule())
                return true;

            if (module.Settings.IsOtherModule && module.DataModule.HasEditRightsOnModule())
                return true;

            return false;
        }

        internal static bool HasCollectionEditAccess(
            OpenContentModuleConfig module, string canonicalCollection, int createdByUserId)
        {
            if (module == null || string.IsNullOrEmpty(canonicalCollection))
                return false;

            var manifest = GetManifest(module);
            if (manifest == null)
                return false;

            return HasCollectionEditAccess(module, manifest, canonicalCollection, createdByUserId, true);
        }

        internal static bool HasCollectionEditAccess(
            OpenContentModuleConfig module, Manifest.Manifest manifest, string collection,
            int createdByUserId, bool allowModuleEdit)
        {
            var role = manifest.GetCollectionEditRole(collection);
            var allItems = manifest.GetCollectionEditRoleAllItems(collection);
            return allowModuleEdit
                ? DnnPermissionsUtils.HasEditPermissions(module, role, allItems, createdByUserId)
                : DnnPermissionsUtils.HasEditRole(module, role, allItems, createdByUserId);
        }

        internal static bool CanReadCollectionInContext(DataSourceContext context)
        {
            return CanReadCollectionInContext(context, HasModuleEditAccess);
        }

        internal static bool CanReadCollectionInContext(DataSourceContext context, Func<int, int, bool> canEdit)
        {
            if (context == null)
                return false;
            if (!CollectionResolver.IsReserved(context.Collection))
                return true;

            return canEdit(context.TabId, context.ActiveModuleId)
                || (context.ModuleId > 0 && context.ModuleId != context.ActiveModuleId
                    && canEdit(Null.NullInteger, context.ModuleId));
        }

        private static bool HasModuleEditAccess(int tabId, int moduleId)
        {
            if (moduleId <= 0)
                return false;

            var resolvedTabId = tabId > 0 ? tabId : Null.NullInteger;
            var moduleInfo = ModuleController.Instance.GetModule(moduleId, resolvedTabId, false);
            return moduleInfo != null
                && ModulePermissionController.HasModuleAccess(SecurityAccessLevel.Edit, "CONTENT", moduleInfo);
        }

        private static Manifest.Manifest GetManifest(OpenContentModuleConfig module)
        {
            return module?.Settings?.Template?.Manifest ?? module?.Settings?.Manifest;
        }
    }
}
