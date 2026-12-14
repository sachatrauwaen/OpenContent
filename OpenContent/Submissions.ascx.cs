/*
' Copyright (c) 2015  Satrabel.com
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
using System.Collections.Generic;
using System.Data;
using System.Dynamic;
using System.Linq;
using System.Web;
using System.Web.Helpers;
using System.Web.UI.WebControls;
using DotNetNuke.Services.Exceptions;
using Satrabel.OpenContent.Components;
using Satrabel.OpenContent.Components.Alpaca;
using Satrabel.OpenContent.Components.Dnn;
using Satrabel.OpenContent.Components.Json;
using Satrabel.OpenContent.Components.Manifest;

namespace Satrabel.OpenContent
{
    public partial class Submissions : DotNetNuke.Entities.Modules.PortalModuleBase
    {
        private const string SubmissionsCollection = OpenContentCollectionAccess.SubmissionsCollectionName;

        private static readonly HashSet<string> SubmissionMetadataColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CreatedOnDate",
            "Id",
            "Title",
            "Error"
        };

        protected void Page_Load(object sender, EventArgs e)
        {
            try
            {
                if (!CanManageSubmissions())
                {
                    excelDownload.Visible = false;
                    gvData.Visible = false;
                    return;
                }

                if (!Page.IsPostBack)
                {
                    DataBindGrid();
                }
            }
            catch (Exception exc) //Module failed to load
            {
                Exceptions.ProcessModuleLoadException(this, exc);
            }
        }

        private bool CanManageSubmissions()
        {
            var module = OpenContentModuleConfig.Create(ModuleConfiguration, PortalSettings);
            var manifest = module.Settings.Template.Manifest;
            return DnnPermissionsUtils.HasEditPermissions(
                module,
                manifest.GetEditRole(),
                manifest.GetEditRoleAllItems(),
                -1);
        }

        private void DataBindGrid()
        {
            var dynData = GetDataAsListOfDynamics();
            var dt = ToDataTable(dynData);
            EnsureGridColumns(dt);
            gvData.DataSource = dt;
            gvData.DataBind();
        }

        private void EnsureGridColumns(DataTable dt)
        {
            while (gvData.Columns.Count > 1)
                gvData.Columns.RemoveAt(1);

            if (dt == null)
                return;

            foreach (DataColumn col in dt.Columns)
            {
                gvData.Columns.Add(new BoundField
                {
                    DataField = col.ColumnName,
                    HeaderText = HttpUtility.HtmlEncode(col.ColumnName),
                    HtmlEncode = true
                });
            }
        }

        private static bool IsSafeSubmissionColumnName(string key)
        {
            return SubmissionMetadataColumns.Contains(key) || AlpacaDataSanitizer.IsSafePropertyName(key);
        }

        protected void ExcelDownload_Click(object sender, EventArgs e)
        {
            if (!CanManageSubmissions())
            {
                return;
            }

            var dynData = GetDataAsListOfDynamics();
            DataTable datatable = ToDataTable(dynData);
            string filename = GetFileNameFromFormName();
            var excelBytes = ExcelUtils.CreateExcel(datatable);
            ExcelUtils.PushDataAsExcelOntoHttpResponse(excelBytes, filename, HttpContext.Current);
        }

        #region Private Methods

        private List<dynamic> GetDataAsListOfDynamics()
        {
            var module = OpenContentModuleConfig.Create(this.ModuleConfiguration, PortalSettings);
            OpenContentController ctrl = new OpenContentController(ModuleContext.PortalId);
            var data = ctrl.GetContents(module.DataModule.ModuleId, SubmissionsCollection).OrderByDescending(c => c.CreatedOnDate);

            var dynData = new List<dynamic>();
            foreach (var item in data)
            {
                dynamic o = new ExpandoObject();
                var dict = (IDictionary<string, object>)o;
                o.CreatedOnDate = item.CreatedOnDate;
                o.Id = item.ContentId;
                o.Title = item.Title;
                try
                {
                    dynamic d = JsonUtils.JsonToDynamic(item.Json);
                    Dictionary<string, object> jdic = Dyn2Dict(d);
                    foreach (var p in jdic)
                    {
                        dict[p.Key] = p.Value;
                    }
                }
                catch (Exception)
                {
                    o.Error = $"Failed to Convert item [{item.ContentId}] to dynamic. Item.CreatedOnDate: {item.CreatedOnDate}";
                }

                dynData.Add(o);
            }
            return dynData;
        }

        private static Dictionary<string, object> Dyn2Dict(dynamic dynObj)
        {
            var dictionary = new Dictionary<string, object>();
            foreach (var name in dynObj.GetDynamicMemberNames())
            {
                dictionary.Add(name, GetProperty(dynObj, name));
            }
            return dictionary;
        }

        private static object GetProperty(object target, string name)
        {
            var site = System.Runtime.CompilerServices.CallSite<Func<System.Runtime.CompilerServices.CallSite, object, object>>.Create(Microsoft.CSharp.RuntimeBinder.Binder.GetMember(0, name, target.GetType(), new[] { Microsoft.CSharp.RuntimeBinder.CSharpArgumentInfo.Create(0, null) }));
            return site.Target(site, target);
        }

        private static string GetFileNameFromFormName()
        {
            //todo determine that current form and create a filename based on the name of the form.
            return "submissions.xlsx";
        }

        private static DataTable ToDataTable(IEnumerable<dynamic> items)
        {
            var data = items.ToArray();
            if (!data.Any()) return null;
            var dt = new DataTable();
            foreach (dynamic d in data)
            {
                foreach (var key in ((IDictionary<string, object>)d).Keys)
                {
                    if (!IsSafeSubmissionColumnName(key) || dt.Columns.Contains(key))
                        continue;

                    dt.Columns.Add(key);
                }
            }
            string[] columnNames = dt.Columns.Cast<DataColumn>()
                .Select(x => x.ColumnName)
                .ToArray();
            foreach (var d in data)
            {
                var row = new List<object>();
                var dic = (IDictionary<string, object>)d;
                foreach (string key in columnNames)
                {
                    if (dic.ContainsKey(key))
                    {
                        object value = dic[key];
                        if (value is DynamicJsonObject)
                        {
                            row.Add(value.ToJson());
                        }
                        else if (value is DynamicJsonArray)
                        {
                            if (key == "Files")
                            {
                                var fileParts = new List<string>();
                                foreach (dynamic file in (DynamicJsonArray)value)
                                {
                                    fileParts.Add(string.Format("{0} ({1})", file.name, file.url));
                                }
                                row.Add(string.Join("; ", fileParts));
                            }
                            else
                            {
                                row.Add(string.Join(";", (DynamicJsonArray)value));
                            }
                        }
                        else
                        {
                            row.Add(value);
                        }
                    }
                    else
                    {
                        row.Add(""); //add empty value to preserve table structure.
                    }
                }
                dt.Rows.Add(row.ToArray());
            }
            return dt;
        }

        #endregion

        protected void btnDelete_Click(object sender, EventArgs e)
        {
            if (!CanManageSubmissions())
            {
                return;
            }

            var btn = (Button)sender;
            int id;
            if (!int.TryParse(btn.CommandArgument, out id))
            {
                return;
            }

            var module = OpenContentModuleConfig.Create(ModuleConfiguration, PortalSettings);
            OpenContentController ctrl = new OpenContentController(ModuleContext.PortalId);
            var data = ctrl.GetContent(id);
            if (data == null ||
                data.ModuleId != module.DataModule.ModuleId ||
                !string.Equals(data.Collection, SubmissionsCollection, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            ctrl.DeleteContent(data);
            DataBindGrid();
        }
    }
}