using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using Satrabel.OpenContent.Components.Datasource;

namespace Satrabel.OpenContent.Components.Alpaca
{
    public static class OpenContentWriteUtils
    {
        public static JObject SanitizeItemData(IDataSource ds, DataSourceContext dsContext, JObject formData)
        {
            if (formData == null)
                return null;

            var cloned = (JObject)formData.DeepClone();
            var alpaca = ds.GetAlpaca(dsContext, true, true, false);
            AlpacaDataSanitizer.Sanitize(cloned, alpaca["schema"], alpaca["options"]);
            return cloned;
        }

        public static JObject SanitizeWithDefinition(JObject formData, JObject formDefinition)
        {
            if (formData == null)
                return null;

            var cloned = (JObject)formData.DeepClone();
            if (formDefinition == null)
                return cloned;

            AlpacaDataSanitizer.Sanitize(cloned, formDefinition["schema"], formDefinition["options"]);
            return cloned;
        }

        public static JObject ExtractItemPayload(JObject wrapper)
        {
            if (wrapper == null)
                return null;

            var prop = wrapper.Properties().FirstOrDefault();
            return prop?.Value as JObject;
        }

        public static void SanitizePayloadProperty(IDataSource ds, DataSourceContext dsContext, JObject wrapper)
        {
            var prop = wrapper?.Properties().FirstOrDefault();
            var payload = prop?.Value as JObject;
            if (payload == null)
                return;

            prop.Value = SanitizeItemData(ds, dsContext, payload);
        }

        public static bool IsAllowedDataSourceAction(IDataSource ds, DataSourceContext dsContext, IDataItem item, string action)
        {
            if (string.IsNullOrWhiteSpace(action))
                return false;

            // FormSubmit sends emails and is only allowed through FormAPIController.Submit
            if (string.Equals(action.Trim(), "FormSubmit", StringComparison.OrdinalIgnoreCase))
                return false;

            var actionsDs = ds as IDataActions;
            if (actionsDs == null)
                return false;

            return actionsDs.GetActions(dsContext, item)
                .Any(a => string.Equals(a.Name, action, StringComparison.OrdinalIgnoreCase));
        }
    }
}