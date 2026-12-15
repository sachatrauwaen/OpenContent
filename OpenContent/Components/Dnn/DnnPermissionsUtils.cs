using System;
using System.Web;
using DotNetNuke.Common;
using DotNetNuke.Common.Utilities;
using DotNetNuke.Entities.Modules;
using DotNetNuke.Entities.Portals;
using DotNetNuke.Entities.Tabs;
using DotNetNuke.Security;
using DotNetNuke.Security.Permissions;
using DotNetNuke.Entities.Users;
using DotNetNuke.Services.Personalization;

namespace Satrabel.OpenContent.Components.Dnn
{
    public static class DnnPermissionsUtils
    {
        public static bool TryValidateDataModuleBinding(ModuleInfo viewModule, ModuleInfo targetModule, UserInfo user, out string errorMessage)
        {
            errorMessage = null;
            if (targetModule == null)
            {
                errorMessage = "The selected data module was not found.";
                return false;
            }
            if (targetModule.IsDeleted)
            {
                errorMessage = "The selected data module is not available.";
                return false;
            }
            if (targetModule.ModuleDefinition.DefinitionName != App.Config.Opencontent)
            {
                errorMessage = "The selected module is not an OpenContent module.";
                return false;
            }
            if (targetModule.OpenContentSettings().IsOtherModule)
            {
                errorMessage = "The selected module cannot be used as a data source because it is already bound to another module.";
                return false;
            }
            if (viewModule != null && targetModule.PortalID != viewModule.PortalID && (user == null || !user.IsSuperUser))
            {
                errorMessage = "You do not have permission to bind a module from another portal.";
                return false;
            }
            if (!new OpenContentModuleInfo(targetModule).HasEditRightsOnModule())
            {
                errorMessage = "You do not have permission to edit content on the selected data module.";
                return false;
            }
            return true;
        }
        public static bool HasAllUsersViewPermissions(this OpenContentModuleConfig module)
        {
            bool blnHasModuleViewPermissions = false;
            if (module.ViewModule != null)
            {
                //DNN already checks SuperUser and Administrator
                blnHasModuleViewPermissions = ModulePermissionController.HasModuleAccess(AppDefinitions.SecurityAccessLevel.View.ToDnnSecurityAccessLevel(), "CONTENT", DnnUtils.GetDnnModule(module.ViewModule));
            }
            return blnHasModuleViewPermissions;
        }

        public static bool HasEditPermissions(OpenContentModuleConfig ocModuleConfig, string editrole, bool editroleAllItems, int createdByUserId, bool isCreate = false)
        {
            bool editRole = HasEditRole(ocModuleConfig, editrole, editroleAllItems, createdByUserId, isCreate);
            bool viewEdit = ocModuleConfig.ViewModule.HasEditRightsOnModule();
            if (!viewEdit && !editRole)
                return false;
            if (!ocModuleConfig.Settings.IsOtherModule)
                return true;
            bool dataEdit = ocModuleConfig.DataModule.HasEditRightsOnModule();
            return dataEdit || editRole;
        }

        /// <summary>
        /// Edit permission for module-scoped data (additional data, cross-item lookups) — not per-item ownership.
        /// </summary>
        public static bool HasModuleWideEditPermissions(OpenContentModuleConfig ocModuleConfig, string editrole, bool editroleAllItems)
        {
            bool viewEdit = ocModuleConfig.ViewModule.HasEditRightsOnModule();
            bool roleModuleWide = HasEditRoleForModuleScope(ocModuleConfig, editrole, editroleAllItems);
            if (!viewEdit && !roleModuleWide)
                return false;
            if (!ocModuleConfig.Settings.IsOtherModule)
                return true;
            bool dataEdit = ocModuleConfig.DataModule.HasEditRightsOnModule();
            return dataEdit || roleModuleWide;
        }

        /// <summary>
        /// Edit permission when an optional list item id is supplied (upload, file browse).
        /// </summary>
        public static bool HasEditPermissionsForItemContext(
            OpenContentModuleConfig ocModuleConfig,
            PortalSettings portalSettings,
            string editrole,
            bool editroleAllItems,
            string itemId)
        {
            if (string.IsNullOrEmpty(itemId) || itemId == "-1")
                return HasEditPermissions(ocModuleConfig, editrole, editroleAllItems, ocModuleConfig.UserId, isCreate: true);
            return OpenContentUploadPathUtils.TryGetAuthorizedItemOwnerUserId(ocModuleConfig, portalSettings, itemId).HasValue;
        }

        /// <summary>
        /// Determines whether current logged in user has edit rights on module.
        /// </summary>
        /// <remarks></remarks>
        public static bool HasEditRightsOnModule(this OpenContentModuleInfo activeModule)
        {
            bool blnHasModuleEditPermissions = false;
            if (activeModule != null)
            {
                //DNN already checks SuperUser and Administrator
                var moduleInfo = DnnUtils.GetDnnModule(activeModule);
                if (moduleInfo == null)
                {
                    App.Services.Logger.Error($"Module {activeModule.ModuleId} of tab {activeModule.TabId} was not found while in HasEditRightsOnModule(). StackTrace: {Environment.StackTrace}");
                    throw new Exception($"(Other)Module was not found. Check your Switch Template config. See log for more info.");
                }
                blnHasModuleEditPermissions = ModulePermissionController.HasModuleAccess(SecurityAccessLevel.Edit, "CONTENT", moduleInfo);
            }
            return blnHasModuleEditPermissions;
        }

        public static bool HasEditRole(OpenContentModuleConfig ocModuleConfig, string editrole, bool editroleAllItems, int createdByUserId, bool isCreate = false)
        {
            if (String.IsNullOrEmpty(editrole)) return false;
            if (editrole.ToLower() == "all") return true;
            if (ocModuleConfig.IsInRole(editrole) && (editroleAllItems || isCreate || createdByUserId == ocModuleConfig.UserId)) return true;
            return false;
        }

        private static bool HasEditRoleForModuleScope(OpenContentModuleConfig ocModuleConfig, string editrole, bool editroleAllItems)
        {
            if (String.IsNullOrEmpty(editrole)) return false;
            if (editrole.ToLower() == "all") return true;
            return ocModuleConfig.IsInRole(editrole) && editroleAllItems;
        }

        public static bool CheckIfEditable(this OpenContentModuleInfo dataModule, OpenContentModuleConfig ocModuleConfig)
        {
            bool isEditable;
            //first check some weird Dnn issue
            if (HttpContext.Current != null && HttpContext.Current.Request.IsAuthenticated)
            {
                var personalization = (PersonalizationInfo)HttpContext.Current.Items["Personalization"];
                if (personalization != null && personalization.UserId == -1)
                {
                    //this should never happen. 
                    //Let us make sure that the wrong value is no longer cached 
                    HttpContext.Current.Items.Remove("Personalization");
                }
            }
            bool blnPreview = ocModuleConfig.PreviewEnabled;
            if (Globals.IsHostTab(ocModuleConfig.TabId))
            {
                blnPreview = false;
            }

            bool blnHasModuleEditPermissions = dataModule.HasEditRightsOnModule();

            if (blnPreview == false && blnHasModuleEditPermissions)
            {
                isEditable = true;
            }
            else
            {
                isEditable = false;
            }
            return isEditable;
        }

        public static bool IsModuleAdmin()
        {
            bool isModuleAdmin = Null.NullBoolean;
            foreach (ModuleInfo objModule in TabController.CurrentPage.Modules)
            {
                if (!objModule.IsDeleted)
                {
                    bool blnHasModuleEditPermissions = ModulePermissionController.HasModuleAccess(SecurityAccessLevel.Edit, Null.NullString, objModule);
                    if (blnHasModuleEditPermissions && objModule.ModuleDefinition.DefaultCacheTime != -1)
                    {
                        isModuleAdmin = true;
                        break;
                    }
                }
            }
            return PortalSettings.Current.ControlPanelSecurity == PortalSettings.ControlPanelPermission.TabEditor && isModuleAdmin;
        }

        public static bool IsPageAdmin()
        {
            bool isPageAdmin = Null.NullBoolean;
            if (TabPermissionController.CanAddContentToPage() || TabPermissionController.CanAddPage() || TabPermissionController.CanAdminPage() || TabPermissionController.CanCopyPage() ||
                TabPermissionController.CanDeletePage() || TabPermissionController.CanExportPage() || TabPermissionController.CanImportPage() || TabPermissionController.CanManagePage())
            {
                isPageAdmin = true;
            }
            return isPageAdmin;
        }
    }
}