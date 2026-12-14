using System;
using DotNetNuke.Entities.Modules;
using System.Collections;
using System.Collections.Generic;
using DotNetNuke.Entities.Portals;
using DotNetNuke.Entities.Users;
using Satrabel.OpenContent.Components.Dnn;

namespace Satrabel.OpenContent.Components
{
    public interface IOpenContentModuleInfo
    {
    }

    public class OpenContentModuleConfig : IOpenContentModuleInfo
    {
        private OpenContentModuleInfo _dataModule;
        private OpenContentSettings _settings;
        private readonly IDictionary _moduleSettings;
        private readonly IDictionary _tabModuleSettings;
        private readonly PortalSettings _portalSettings;

        private OpenContentModuleConfig(ModuleInfo viewModule, PortalSettings portalSettings)
        {
            if (viewModule == null)
            {
                throw new ArgumentNullException(nameof(viewModule),
                    "OpenContent module was null. The moduleId/tabId pair was not found or was not passed in.");
            }

            ViewModule = new OpenContentModuleInfo(viewModule);
            PortalId = viewModule.PortalID;
            _moduleSettings = viewModule.ModuleSettings;
            _tabModuleSettings = viewModule.TabModuleSettings;
            _portalSettings = portalSettings;
        }

        public static OpenContentModuleConfig Create(int moduleId, int tabId, PortalSettings portalSettings)
        {
            var viewModule = DnnUtils.GetDnnModule(tabId, moduleId);
            if (viewModule == null)
            {
                throw new InvalidOperationException(
                    $"No DNN module found for tabId={tabId}, moduleId={moduleId}. " +
                    "Check that the module exists on that page (e.g. dataSourceConfig membersModuleId/membersTabId, or OtherModule settings).");
            }
            return Create(viewModule, portalSettings);
        }

        public static OpenContentModuleConfig Create(ModuleInfo viewModule, PortalSettings portalSettings)
        {
            return new OpenContentModuleConfig(viewModule, portalSettings);
        }

        public OpenContentModuleInfo ViewModule { get; }
        public OpenContentModuleInfo DataModule
        {
            get
            {
                if (Settings.ModuleId > 0 && _dataModule == null)
                {
                    var dataPortalId = Settings.IsOtherPortal ? Settings.PortalId : PortalId;
                    _dataModule = new OpenContentModuleInfo(dataPortalId, Settings.TabId, Settings.ModuleId);
                }
                else if (_dataModule == null)
                {
                    _dataModule = ViewModule;
                }
                return _dataModule;
            }
        }

        public OpenContentSettings Settings
        {
            get
            {
                if (_settings == null)
                    _settings = new OpenContentSettings(ComponentSettingsInfo.Create(_moduleSettings, _tabModuleSettings));
                return _settings;
            }
        }

        #region Methods

        public int GetDetailTabId()
        {
            return Settings.DetailTabId > 0 ? Settings.DetailTabId : (Settings.TabId > 0 ? Settings.TabId : ViewModule.TabId);
        }

        public bool IsListMode()
        {
            return Settings.Template != null && Settings.Template.IsListTemplate;
        }

        public bool IsInRole(string editrole)
        {
            return _portalSettings.UserInfo.IsInRole(editrole);
        }

        public string GetUrl(int detailTabId, string getCurrentCultureCode)
        {
            return DnnUrlUtils.NavigateUrl(detailTabId, _portalSettings, getCurrentCultureCode);
        }

        internal string GetUrl(int detailTabId, string cultureCode, string pagename, string idParam)
        {
            return DnnUrlUtils.NavigateUrl(detailTabId, cultureCode, _portalSettings,  pagename, idParam);
        }

        public string EditUrl(string id, string itemId, int viewModuleModuleId)
        {
            return DnnUrlUtils.EditUrl(id, itemId, viewModuleModuleId, _portalSettings);
        }

        public string EditAddDataUrl(string id, string itemId, int viewModuleModuleId)
        {
            return DnnUrlUtils.EditAddDataUrl(id, itemId, viewModuleModuleId, _portalSettings);
        }
        
        internal string EditUrl(int moduleId)
        {
            return DnnUrlUtils.EditUrl(moduleId, _portalSettings);
        }

        #endregion

        #region Properties

        public int TabId => ViewModule.TabId;
        public int ModuleId => ViewModule.ModuleId;
        public int UserId => _portalSettings.UserId;
        public IList<UserRoleInfo> UserRoles => _portalSettings.UserInfo.Social.Roles;
        public int PortalId { get; }
        public string HomeDirectory => _portalSettings.HomeDirectory;
        public bool CanvasUnavailable => _portalSettings == null;
        public string HostName => _portalSettings.PortalAlias.HTTPAlias;
        public bool PreviewEnabled => _portalSettings != null && (_portalSettings.UserMode == PortalSettings.Mode.View);

        public string PortalName => _portalSettings.PortalName;

        public string TabName => _portalSettings.ActiveTab.TabName;
        #endregion
    }


}