using DotNetNuke.Services.FileSystem;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Satrabel.OpenContent.Components.Form
{
    /// <summary>
    /// Server-side whitelist of files that may be attached to form notification emails.
    /// It is built by FormAPIController from the files uploaded in the current request,
    /// never from client supplied data.
    /// </summary>
    public class FormAttachmentPolicy
    {
        public const string UploadRootFolder = "OpenContent/FormFiles/";

        public int PortalId { get; }
        public int ModuleId { get; }
        public IList<int> FileIds { get; }

        public FormAttachmentPolicy(int portalId, int moduleId, IEnumerable<int> fileIds)
        {
            PortalId = portalId;
            ModuleId = moduleId;
            FileIds = (fileIds ?? Enumerable.Empty<int>()).Distinct().ToList();
        }

        public JObject ToJson()
        {
            return new JObject
            {
                ["portalId"] = PortalId,
                ["moduleId"] = ModuleId,
                ["fileIds"] = new JArray(FileIds)
            };
        }

        public static FormAttachmentPolicy FromJson(JObject json)
        {
            if (json == null) return null;
            var portalId = json["portalId"];
            var moduleId = json["moduleId"];
            if (portalId?.Type != JTokenType.Integer || moduleId?.Type != JTokenType.Integer)
                return null;
            var ids = (json["fileIds"] as JArray)?
                .Where(t => t.Type == JTokenType.Integer)
                .Select(t => t.Value<int>()) ?? Enumerable.Empty<int>();
            return new FormAttachmentPolicy(portalId.Value<int>(), moduleId.Value<int>(), ids);
        }

        public bool IsAllowed(IFileInfo file)
        {
            if (file == null) return false;
            if (file.PortalId != PortalId) return false;
            if (!FileIds.Contains(file.FileId)) return false;

            var folder = (file.Folder ?? "").Replace('\\', '/');
            var expected = UploadRootFolder + ModuleId + "/";
            return folder.Equals(expected, StringComparison.OrdinalIgnoreCase)
                   || folder.Equals(expected.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
        }
    }
}
