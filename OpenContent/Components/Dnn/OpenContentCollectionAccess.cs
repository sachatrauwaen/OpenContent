using System;
using System.Collections.Generic;
using Satrabel.OpenContent.Components;
using Satrabel.OpenContent.Components.Manifest;

namespace Satrabel.OpenContent.Components.Dnn
{
    public static class OpenContentCollectionAccess
    {
        public const string SubmissionsCollectionName = "Submissions";

        public static bool IsBlockedCollection(string collectionName)
        {
            return string.Equals(collectionName, SubmissionsCollectionName, StringComparison.OrdinalIgnoreCase);
        }

        public static bool TryValidateContentCollection(
            OpenContentModuleConfig module,
            string requestedName,
            out string canonicalName,
            out string error)
        {
            canonicalName = null;
            error = null;

            if (string.IsNullOrWhiteSpace(requestedName))
            {
                error = "Collection name is required.";
                return false;
            }

            if (IsBlockedCollection(requestedName))
            {
                error = "Collection is not available.";
                return false;
            }

            var declared = BuildDeclaredCollectionMap(module);
            if (!declared.TryGetValue(requestedName, out canonicalName))
            {
                error = "Collection is not declared in the module manifest.";
                return false;
            }

            return true;
        }

        public static bool HasCollectionViewAccess(OpenContentModuleConfig module, string canonicalCollection)
        {
            if (module == null || string.IsNullOrEmpty(canonicalCollection))
                return false;

            var manifest = module.Settings?.Template?.Manifest ?? module.Settings?.Manifest;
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

        public static bool HasCollectionEditAccess(OpenContentModuleConfig module, string canonicalCollection, int createdByUserId)
        {
            if (module == null || string.IsNullOrEmpty(canonicalCollection))
                return false;

            var manifest = module.Settings?.Template?.Manifest ?? module.Settings?.Manifest;
            if (manifest == null)
                return false;

            return DnnPermissionsUtils.HasEditPermissions(
                module,
                manifest.GetCollectionEditRole(canonicalCollection),
                manifest.GetCollectionEditRoleAllItems(canonicalCollection),
                createdByUserId);
        }

        private static Dictionary<string, string> BuildDeclaredCollectionMap(OpenContentModuleConfig module)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (module?.Settings == null)
                return map;

            var manifest = module.Settings.Manifest;
            if (manifest?.Collections != null)
            {
                foreach (var key in manifest.Collections.Keys)
                {
                    if (!string.IsNullOrEmpty(key) && !IsBlockedCollection(key))
                        map[key] = key;
                }
            }

            var template = module.Settings.Template;
            if (template != null)
            {
                var primary = string.IsNullOrEmpty(template.Collection)
                    ? App.Config.DefaultCollection
                    : template.Collection;
                if (!IsBlockedCollection(primary))
                    map[primary] = primary;

                AddModelCollectionKeys(map, template.Main?.Model);
                AddModelCollectionKeys(map, template.Detail?.Model);
                if (template.Views != null)
                {
                    foreach (var view in template.Views.Values)
                        AddModelCollectionKeys(map, view?.Model);
                }
            }
            else if (!map.ContainsKey(App.Config.DefaultCollection))
            {
                map[App.Config.DefaultCollection] = App.Config.DefaultCollection;
            }

            return map;
        }

        private static void AddModelCollectionKeys(
            Dictionary<string, string> map,
            Dictionary<string, CollectionManifest> model)
        {
            if (model == null)
                return;

            foreach (var key in model.Keys)
            {
                if (string.IsNullOrEmpty(key) || IsBlockedCollection(key))
                    continue;
                map[key] = key;
            }
        }
    }
}