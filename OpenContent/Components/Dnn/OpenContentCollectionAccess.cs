using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using DotNetNuke.Common.Utilities;
using DotNetNuke.Entities.Modules;
using DotNetNuke.Security;
using DotNetNuke.Security.Permissions;
using Satrabel.OpenContent.Components;
using Satrabel.OpenContent.Components.Datasource;
using Satrabel.OpenContent.Components.Manifest;

namespace Satrabel.OpenContent.Components.Dnn
{
    public sealed class CollectionWriteSession
    {
        public OpenContentModuleConfig Module { get; set; }
        public string Collection { get; set; }
        public IDataSource DataSource { get; set; }
        public DataSourceContext DataContext { get; set; }
        public IDataItem Item { get; set; }
    }

    /// <summary>
    /// Maps API entity names to content collections declared by the module template/manifest
    /// and evaluates collection-level view/edit roles from manifest permissions.
    /// </summary>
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

        public static bool HasCollectionEditAccess(OpenContentModuleConfig module, string canonicalCollection, int createdByUserId)
        {
            if (module == null || string.IsNullOrEmpty(canonicalCollection))
                return false;

            var manifest = GetManifest(module);
            if (manifest == null)
                return false;

            return DnnPermissionsUtils.HasEditPermissions(
                module,
                manifest.GetCollectionEditRole(canonicalCollection),
                manifest.GetCollectionEditRoleAllItems(canonicalCollection),
                createdByUserId);
        }

        public static HttpResponseMessage TryResolveReadCollection(
            HttpRequestMessage request,
            OpenContentModuleConfig module,
            string requestedCollection,
            out string collection)
        {
            collection = null;
            string error;
            if (!TryValidateContentCollection(module, requestedCollection, out collection, out error))
                return request.CreateResponse(HttpStatusCode.NotFound);
            if (!HasCollectionViewAccess(module, collection))
                return request.CreateResponse(HttpStatusCode.Unauthorized);
            return null;
        }

        public static HttpResponseMessage TryResolveEditCollection(
            HttpRequestMessage request,
            OpenContentModuleConfig module,
            string requestedCollection,
            int createdByUserId,
            out string collection)
        {
            collection = null;
            string error;
            if (!TryValidateContentCollection(module, requestedCollection, out collection, out error))
                return request.CreateResponse(HttpStatusCode.NotFound);
            if (!HasCollectionEditAccess(module, collection, createdByUserId))
                return request.CreateResponse(HttpStatusCode.Unauthorized);
            return null;
        }

        public static HttpResponseMessage TryBeginCollectionWrite(
            HttpRequestMessage request,
            OpenContentModuleConfig module,
            int userId,
            string requestedCollection,
            string id,
            bool loadItem,
            out CollectionWriteSession session)
        {
            session = null;
            string collection;
            string error;
            if (!TryValidateContentCollection(module, requestedCollection, out collection, out error))
                return request.CreateResponse(HttpStatusCode.NotFound);

            var ds = DataSourceManager.GetDataSource(module.Settings.Manifest.DataSource);
            var dsContext = OpenContentUtils.CreateDataContext(module, userId);
            dsContext.Collection = collection;

            IDataItem dsItem = null;
            int createdByUserId = -1;
            if (loadItem)
            {
                if (module.IsListMode())
                {
                    if (id != null)
                    {
                        dsItem = ds.Get(dsContext, id);
                        if (dsItem != null)
                            createdByUserId = dsItem.CreatedByUserId;
                    }
                }
                else
                {
                    dsContext.Single = true;
                    dsItem = ds.Get(dsContext, null);
                    if (dsItem != null)
                        createdByUserId = dsItem.CreatedByUserId;
                }
            }

            if (!HasCollectionEditAccess(module, collection, createdByUserId))
                return request.CreateResponse(HttpStatusCode.Unauthorized);

            session = new CollectionWriteSession
            {
                Module = module,
                Collection = collection,
                DataSource = ds,
                DataContext = dsContext,
                Item = dsItem
            };
            return null;
        }

        public static bool CanReadCollectionInContext(DataSourceContext context)
        {
            if (context == null || !IsBlockedCollection(context.Collection))
                return true;

            if (HasModuleEditAccess(context.TabId, context.ActiveModuleId))
                return true;

            if (context.ModuleId > 0 && context.ModuleId != context.ActiveModuleId && HasModuleEditAccess(Null.NullInteger, context.ModuleId))
                return true;

            return false;
        }

        private static bool HasModuleEditAccess(int tabId, int moduleId)
        {
            if (moduleId <= 0)
                return false;

            var resolvedTabId = tabId > 0 ? tabId : Null.NullInteger;
            var moduleInfo = ModuleController.Instance.GetModule(moduleId, resolvedTabId, false);
            return moduleInfo != null && ModulePermissionController.HasModuleAccess(SecurityAccessLevel.Edit, "CONTENT", moduleInfo);
        }

        private static Manifest.Manifest GetManifest(OpenContentModuleConfig module)
        {
            return module?.Settings?.Template?.Manifest ?? module?.Settings?.Manifest;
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
