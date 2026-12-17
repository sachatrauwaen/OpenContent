using DotNetNuke.Entities.Modules;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Satrabel.OpenContent.Components;
using Satrabel.OpenContent.Components.Alpaca;

namespace Satrabel.OpenContent.Components.Form
{
    public static class FormSubmitGuard
    {
        public static bool TryGetFormContext(
            ModuleInfo activeModule,
            out JObject formDef,
            out JObject formSettingsJson,
            out string error)
        {
            formDef = null;
            formSettingsJson = null;
            error = null;

            if (activeModule == null)
            {
                error = "Module not found.";
                return false;
            }

            var settings = activeModule.OpenContentSettings();
            if (!settings.TemplateAvailable || !OpenContentUtils.FormExist(settings.TemplateDir))
            {
                error = "This module does not have a form definition.";
                return false;
            }

            string jsonSettings = activeModule.ModuleSettings["formsettings"] as string;
            if (string.IsNullOrWhiteSpace(jsonSettings))
            {
                error = "Form settings are not configured.";
                return false;
            }

            try
            {
                formSettingsJson = JObject.Parse(jsonSettings);
            }
            catch (JsonReaderException)
            {
                error = "Form settings are invalid.";
                return false;
            }

            if (!(formSettingsJson["Settings"] is JObject))
            {
                error = "Form settings are incomplete.";
                return false;
            }

            formDef = new FormBuilder(settings.TemplateDir).BuildForm("form");
            if (!(formDef?["schema"] is JObject))
            {
                error = "Form definition schema is missing.";
                return false;
            }

            return true;
        }
    }
}