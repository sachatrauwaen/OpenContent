#region Copyright

// 
// Copyright (c) 2015-2016
// by Satrabel
// 

#endregion

#region Using Statements

using System;
using DotNetNuke.Entities.Modules;
using DotNetNuke.Common;
using Satrabel.OpenContent.Components;
using Satrabel.OpenContent.Components.Alpaca;
using Satrabel.OpenContent.Components.Dnn;
using Satrabel.OpenContent.Components.Manifest;
using Satrabel.OpenContent.Components.Render;
using Satrabel.OpenContent.Components.UI;

#endregion

namespace Satrabel.OpenContent
{
    public partial class Edit : PortalModuleBase
    {
        public AlpacaContext AlpacaContext { get; set; }
        
        protected override void OnInit(EventArgs e)
        {
            base.OnInit(e);
            var moduleConfig = OpenContentModuleConfig.Create(ModuleConfiguration, PortalSettings);
            var manifest = moduleConfig.Settings.Manifest;
            if (!DnnPermissionsUtils.HasEditPermissions(
                moduleConfig, manifest.GetEditRole(), manifest.GetEditRoleAllItems(), -1))
            {
                Visible = false;
                return;
            }

            var pageContext = new WebFormsPageContext(Page, this);
            
            string itemId = Request.QueryString["id"];
            
            var editController = new EditControl(ModuleContext, pageContext, LocalResourceFile);
            /*
            module.Text = editController.Invoke(itemId);
            */
            // Create client IDs container
            var clientIds = new EditControlClientIds
            {
                ScopeWrapper = ScopeWrapper.ClientID,
                Cancel = hlCancel.ClientID,
                Save = cmdSave.ClientID,
                Copy = cmdCopy.ClientID,
                Delete = hlDelete.ClientID,
                Versions = ddlVersions.ClientID
            };

            var Model = editController.CreateEditModel(itemId, clientIds);
            AlpacaContext = Model.AlpacaContext;
            
            // Configure URLs
            hlCancel.NavigateUrl = Globals.NavigateURL();
            cmdSave.NavigateUrl = Globals.NavigateURL();
            cmdCopy.NavigateUrl = Globals.NavigateURL();
            
            // Set URLs in model for reference
            Model.CancelUrl = hlCancel.NavigateUrl;
            Model.SaveUrl = cmdSave.NavigateUrl;
            Model.CopyUrl = cmdCopy.NavigateUrl;
            
            // Configure delete confirmation message
            Model.DeleteConfirmMessage = LocalizeSafeJsString("txtDeleteConfirmMessage");
            if (Model.IsMultiLingual)
            {
                Model.DeleteConfirmMessage = LocalizeSafeJsString("txtMLDeleteConfirmMessage");
            }
            Model.AlpacaContext.DeleteConfirmMessage = Model.DeleteConfirmMessage;
            
            // Set control visibility
            cmdCopy.Visible = Model.IsCopyVisible;
            hlDelete.Visible = Model.IsDeleteVisible;

            var alpaca = new AlpacaEngine(
                 Model.PageContext,
                 Model.PortalId,
                 Model.Settings.Template.ManifestFolderUri.FolderPath,
                 Model.TemplatePrefix);

            alpaca.RegisterAll(
                Model.Bootstrap,
                Model.LoadBootstrap,
                Model.LoadGlyphicons,
                Model.BuilderV2);

        }
      
        
    }
}

