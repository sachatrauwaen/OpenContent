/*
' Copyright (c) 2015-2016 Satrabel.be
'  All rights reserved.
' 
' THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED
' TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL
' THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF
' CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER
' DEALINGS IN THE SOFTWARE.
' 
*/

using System;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using DotNetNuke.Common.Utilities;
using DotNetNuke.Data;
using Newtonsoft.Json.Linq;
using Satrabel.OpenContent.Components.Json;
using DotNetNuke.Entities.Portals;

namespace Satrabel.OpenContent.Components
{
    public class AdditionalDataController
    {
        #region Commands

        public void AddData(AdditionalDataInfo data)
        {
            OpenContentVersion ver = new OpenContentVersion()
            {
                Json = data.Json.ToJObject("Adding AdditionalData"),
                CreatedByUserId = data.CreatedByUserId,
                CreatedOnDate = data.CreatedOnDate,
                LastModifiedByUserId = data.LastModifiedByUserId,
                LastModifiedOnDate = data.LastModifiedOnDate
            };
            var versions = new List<OpenContentVersion>();
            versions.Add(ver);
            data.Versions = versions;
            using (IDataContext ctx = DataContext.Instance())
            {
                var rep = ctx.GetRepository<AdditionalDataInfo>();
                rep.Insert(data);
            }
        }
        public void DeleteData(AdditionalDataInfo data)
        {
            using (IDataContext ctx = DataContext.Instance())
            {
                var rep = ctx.GetRepository<AdditionalDataInfo>();
                rep.Delete(data);
            }
        }

        public void UpdateData(AdditionalDataInfo data)
        {
            OpenContentVersion ver = new OpenContentVersion()
            {
                Json = data.Json.ToJObject("UpdateContent"),
                CreatedByUserId = data.CreatedByUserId,
                CreatedOnDate = data.CreatedOnDate,
                LastModifiedByUserId = data.LastModifiedByUserId,
                LastModifiedOnDate = data.LastModifiedOnDate
            };
            var versions = data.Versions;
            if (versions.Count == 0 || versions[0].Json.ToString() != data.Json)
            {
                versions.Insert(0, ver);
                if (versions.Count > App.Services.CreateGlobalSettingsRepository().GetMaxVersions())
                {
                    versions.RemoveAt(versions.Count - 1);
                }
                data.Versions = versions;
            }
            using (IDataContext ctx = DataContext.Instance())
            {
                var rep = ctx.GetRepository<AdditionalDataInfo>();
                rep.Update(data);
            }
        }

        #endregion

        #region Queries

        public IEnumerable<AdditionalDataInfo> GetDatas(string scope)
        {
            IEnumerable<AdditionalDataInfo> content;

            using (IDataContext ctx = DataContext.Instance())
            {
                var rep = ctx.GetRepository<AdditionalDataInfo>();
                content = rep.Get(scope);
            }
            return content;
        }

        public AdditionalDataInfo GetData(int dataId)
        {
            AdditionalDataInfo data;
            using (IDataContext ctx = DataContext.Instance())
            {
                var rep = ctx.GetRepository<AdditionalDataInfo>();
                data = rep.GetById(dataId);
            }
            return data;
        }

        public AdditionalDataInfo GetData(string scope, string key)
        {
            AdditionalDataInfo content = null;

            using (IDataContext ctx = DataContext.Instance())
            {
                var rep = ctx.GetRepository<AdditionalDataInfo>();
                var lst = rep.Get(scope);
                if (lst != null)
                {
                    content = lst.SingleOrDefault(d => string.Equals(d.DataKey, key, StringComparison.InvariantCultureIgnoreCase));
                }
            }
            return content;
        }

        #endregion

        #region Export / Import

        /// <summary>
        /// Exports the additional data of one scope/key as an xml fragment (&lt;additionaldata&gt;).
        /// The raw scope (which contains source specific ids) is not exported, only the scope type,
        /// so the data can be imported in another module/site.
        /// </summary>
        /// <param name="scopeType">portal, tab, tabmodule or module</param>
        /// <param name="scope">The resolved scope (eg module/123), see <see cref="AdditionalDataUtils.GetScope(string,int,int,int,int)"/></param>
        /// <param name="key">The data key in the scope</param>
        /// <returns>Xml fragment, or empty string when no data exists</returns>
        public string ExportDataXml(string scopeType, string scope, string key)
        {
            var data = GetData(scope, key);
            if (data == null) return "";

            var xml = new StringBuilder();
            xml.Append("<additionaldata>");
            xml.Append("<scopeType>").Append(XmlUtils.XMLEncode(scopeType ?? "")).Append("</scopeType>");
            xml.Append("<key>").Append(XmlUtils.XMLEncode(key)).Append("</key>");
            xml.Append("<json>").Append(XmlUtils.XMLEncode(data.Json ?? "")).Append("</json>");
            xml.Append("</additionaldata>");
            return xml.ToString();
        }

        /// <summary>
        /// Imports additional data into a scope. Existing data (same scope and key) is skipped.
        /// </summary>
        /// <param name="scope">The resolved target scope (eg module/123)</param>
        /// <param name="key">The data key in the scope</param>
        /// <param name="json">The json to import</param>
        /// <param name="userId">The importing user</param>
        /// <returns>True if the data was added, false if it was skipped because it already exists</returns>
        public bool ImportData(string scope, string key, string json, int userId)
        {
            if (string.IsNullOrEmpty(scope)) throw new ArgumentNullException(nameof(scope));
            if (string.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));

            // validate json before touching the database
            var token = JToken.Parse(json);

            if (GetData(scope, key) != null)
            {
                return false;
            }
            var now = DateTime.Now;
            AddData(new AdditionalDataInfo()
            {
                Scope = scope,
                DataKey = key,
                Json = token.ToString(),
                CreatedByUserId = userId,
                CreatedOnDate = now,
                LastModifiedByUserId = userId,
                LastModifiedOnDate = now
            });
            return true;
        }

        #endregion

        /* slow !!!
        public OpenContentInfo GetContent(int ContentId, int moduleId)
        {
            OpenContentInfo Content;

            using (IDataContext ctx = DataContext.Instance())
            {
                var rep = ctx.GetRepository<OpenContentInfo>();
                Content = rep.GetById(ContentId, moduleId);                
            }
            return Content;
        }
         */
    }
}
