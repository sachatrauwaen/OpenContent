using DotNetNuke.Common;
using DotNetNuke.Common.Utilities;
using DotNetNuke.Entities.Modules;
using DotNetNuke.Entities.Portals;
using DotNetNuke.Entities.Profile;
using DotNetNuke.Entities.Users;
using DotNetNuke.Entities.Users.Membership;
using DotNetNuke.Security;
using DotNetNuke.Security.Membership;
using DotNetNuke.Security.Permissions;
using DotNetNuke.Security.Roles;
using DotNetNuke.Services.Mail;
using Newtonsoft.Json.Linq;
using Satrabel.OpenContent.Components.Alpaca;
using System;
using System.Collections.Generic;
using System.Linq;
using Satrabel.OpenContent.Components.Datasource.Search;
using Satrabel.OpenContent.Components.Logging;
using Satrabel.OpenContent.Components.Lucene;
using Satrabel.OpenContent.Components.Lucene.Config;
using Satrabel.OpenContent.Components.Form;
using DotNetNuke.Services.FileSystem;

namespace Satrabel.OpenContent.Components.Datasource
{
    public class DnnUsersDataSource : DefaultDataSource, IDataActions, IDataIndex
    {
        private const string REGISTERED_USERS = "Registered Users";
        private const string INDEX_SCOPE = "DnnUsers";

        public override string Name => "Satrabel.DnnUsers";

        public override IDataItem Get(DataSourceContext context, string id)
        {
            //return GetAll(context, null).Items.SingleOrDefault(i => i.Id == id);
            var user = UserController.GetUserById(context.PortalId, int.Parse(id));
            if (user == null) return null;
            if (IsAdministrator(user, context.PortalId))
            {
                throw new Exception("Not autorized to get Administrator users");
            }
            return ToData(user);
        }
        private static IDataItem ToData(UserInfo user)
        {
            var item = new DefaultDataItem(user.UserID.ToString())
            {
                Title = user.DisplayName,
                Data = JObject.FromObject(new
                {
                    user.UserID,
                    user.DisplayName,
                    user.Username,
                    user.FirstName,
                    user.LastName,
                    user.Email,
                    user.Membership.Approved,
                    user.Membership.LockedOut,
                    user.IsDeleted
                }),
                CreatedByUserId = user.CreatedByUserID,
                LastModifiedByUserId = user.LastModifiedByUserID,
                LastModifiedOnDate = user.LastModifiedOnDate,
                CreatedOnDate = user.CreatedOnDate,
                Item = user
            };
            item.Data["Profile"] = new JObject();
            foreach (ProfilePropertyDefinition def in user.Profile.ProfileProperties)
            {
                //ProfilePropertyAccess.GetRichValue(def, )
                if (def.PropertyName.ToLower() == "photo")
                {
                    item.Data["Profile"]["PhotoURL"] = user.Profile.PhotoURL;
                    item.Data["Profile"][def.PropertyName] = def.PropertyValue;
                }
                else if (string.IsNullOrEmpty(def.PropertyValue))
                {
                    item.Data["Profile"][def.PropertyName] = null;
                }
                else if (def.PropertyValue == bool.FalseString)
                {
                    item.Data["Profile"][def.PropertyName] = false;
                }
                else if (def.PropertyValue == bool.TrueString)
                {
                    item.Data["Profile"][def.PropertyName] = true;
                }
                else
                {

                    try
                    {
                        var j = JToken.Parse(def.PropertyValue);
                        if (j.Type == JTokenType.Array)
                        {
                            item.Data["Profile"][def.PropertyName] = j;
                        }
                        else if (j.Type == JTokenType.Object)
                        {
                            item.Data["Profile"][def.PropertyName] = j;
                        }
                        else
                        {
                            item.Data["Profile"][def.PropertyName] = def.PropertyValue;
                        }
                    }
                    catch (Exception)
                    {
                        item.Data["Profile"][def.PropertyName] = def.PropertyValue;
                    }
                }
            }
            var roles = new JArray();
            item.Data["Roles"] = roles;
            foreach (var role in user.Roles)
            {
                if (role != REGISTERED_USERS)
                {
                    roles.Add(role);
                }
            }
            return item;
        }

        public override IDataItems GetAll(DataSourceContext context, Select selectQuery)
        {
            ReIndexIfNeeded(context.ModuleId, context.TabId, context.PortalId);
            if (context.Index && selectQuery != null)
            {
                SearchResults docs = LuceneUtils.Search(INDEX_SCOPE, selectQuery);
                if (LogContext.IsLogActive)
                {
                    var logKey = "Lucene query";
                    LogContext.Log(context.ActiveModuleId, logKey, "Filter", docs.ResultDefinition.Filter);
                    LogContext.Log(context.ActiveModuleId, logKey, "Query", docs.ResultDefinition.Query);
                    LogContext.Log(context.ActiveModuleId, logKey, "Sort", docs.ResultDefinition.Sort);
                    LogContext.Log(context.ActiveModuleId, logKey, "PageIndex", docs.ResultDefinition.PageIndex);
                    LogContext.Log(context.ActiveModuleId, logKey, "PageSize", docs.ResultDefinition.PageSize);
                }
                int total = docs.TotalResults;
                var dataList = new List<IDataItem>();
                foreach (string item in docs.ids)
                {
                    var user = UserController.GetUserById(context.PortalId, int.Parse(item));
                    if (user != null)
                    {
                        dataList.Add(ToData(user));
                    }
                    else
                    {
                        App.Services.Logger.Debug($"DnnUsersDataSource.GetAll() ContentItem not found [{item}]");
                    }
                }
                return new DefaultDataItems()
                {
                    Items = dataList,
                    Total = total,
                    DebugInfo = docs.ResultDefinition.Filter + " - " + docs.ResultDefinition.Query + " - " + docs.ResultDefinition.Sort
                };
            }
            else
            {
                int pageIndex = 0;
                int pageSize = 100000;
                int total = 0;
                IEnumerable<UserInfo> users;
                if (selectQuery != null)
                {

                    var ruleDisplayName = selectQuery.Query.FilterRules.FirstOrDefault(f => f.Field == "DisplayName");
                    var ruleRoles = selectQuery.Query.FilterRules.FirstOrDefault(f => f.Field == "Roles");
                    var ruleApproved = selectQuery.Query.FilterRules.FirstOrDefault(f => f.Field == "Approved");

                    if (ruleDisplayName != null)
                    {
                        string displayName = "%"+ruleDisplayName.Value.AsString + "%";
                        users = UserController.GetUsersByDisplayName(context.PortalId, displayName, pageIndex, pageSize, ref total, true, false).Cast<UserInfo>();
                    }
                    else
                    {
                        users = UserController.GetUsers(context.PortalId, pageIndex, pageSize, ref total, true, false).Cast<UserInfo>();
                    }
                    var userCount = users.Count();
                    if (ruleRoles != null)
                    {
                        var roleNames = ruleRoles.MultiValue.Select(r => r.AsString).ToList();
                        users = users.Where(u => u.Roles.Intersect(roleNames).Any());
                    }
                    if (ruleApproved != null)
                    {
                        var val = bool.Parse(ruleApproved.Value.AsString);
                        users = users.Where(u => u.Membership.Approved == val);
                    }
                    total = users.Count();
                    pageIndex = selectQuery.PageIndex;
                    pageSize = selectQuery.PageSize;
                    users = users.Skip(pageIndex * pageSize).Take(pageSize);
                }
                else
                {
                    users = UserController.GetUsers(context.PortalId, pageIndex, pageSize, ref total, true, false).Cast<UserInfo>();
                }
                users = users.ToList(); // evaluate once
                int excluded = users.Count(u => IsAdministrator(u, context.PortalId));
                users = users.Where(u => !IsAdministrator(u, context.PortalId));

                var dataList = new List<IDataItem>();
                foreach (var user in users)
                {
                    dataList.Add(ToData(user));
                }
                return new DefaultDataItems()
                {
                    Items = dataList,
                    Total = total - excluded,
                    //DebugInfo = 
                };
            }
        }

        public override JObject GetAlpaca(DataSourceContext context, bool schema, bool options, bool view)
        {
            var fb = new FormBuilder(new FolderUri(context.TemplateFolder));
            var alpaca = fb.BuildForm("", context.CurrentCultureCode);
            return alpaca;
        }
        public override void Add(DataSourceContext context, Newtonsoft.Json.Linq.JToken data)
        {
            EnsureEditPermission(context);
            var schema = GetAlpaca(context, true, false, false)["schema"] as JObject;
            var user = new UserInfo
            {
                AffiliateID = Null.NullInteger,
                PortalID = context.PortalId,
                IsDeleted = false,
                IsSuperUser = false,
                Profile = new UserProfile()
            };

            //user.LastIPAddress = Request.UserHostAddress
            var ps = PortalSettings.Current;
            user.Profile.InitialiseProfile(ps.PortalId, true);
            user.Profile.PreferredLocale = ps.DefaultLanguage;
            user.Profile.PreferredTimeZone = ps.TimeZone;
            if (HasProperty(schema, "", "Username"))
            {
                user.Username = data["Username"]?.ToString() ?? "";
            }
            if (HasProperty(schema, "", "Password"))
            {
                user.Membership.Password = data["Password"]?.ToString() ?? "";
            }
            FillUser(data, schema, user);
            FillProfile(data, schema, user, false);
            UpdateDisplayName(context, user);
            if (string.IsNullOrEmpty(user.DisplayName))
            {
                user.DisplayName = user.FirstName + " " + user.LastName;
            }
            user.Membership.Approved = data["Approved"] != null ? ((bool)(data["Approved"] as JValue)?.Value) : true;
            var newUser = user;
            var createStatus = UserController.CreateUser(ref newUser);
            bool notify = true;
            if (createStatus == UserCreateStatus.Success)
            {
                string strMessage = "";
                if (notify)
                {
                    //Send Notification to User
                    if (ps.UserRegistration == (int)Globals.PortalRegistrationType.VerifiedRegistration)
                    {
                        strMessage += Mail.SendMail(newUser, MessageType.UserRegistrationVerified, ps);
                    }
                    else
                    {
                        strMessage += Mail.SendMail(newUser, MessageType.UserRegistrationPublic, ps);
                    }
                }
                if (!string.IsNullOrEmpty(strMessage))
                {
                    App.Services.Logger.Error($"Error sending notification email: [{strMessage}]");
                    //don't throw error, otherwise item does not get indexed.
                    //throw new Exception($"Error sending notification email: {strMessage}"); 
                }
                FillProfile(data, schema, user, true);
                UpdateRoles(context, data, schema, user);
            }
            else
            {
                App.Services.Logger.Error($"Creation of user failed with createStatus: {createStatus}");
                throw new DataNotValidException(App.Services.Localizer.GetString(createStatus.ToString()) + " (1)");
            }
            var indexConfig = OpenContentUtils.GetIndexConfig(new FolderUri(context.TemplateFolder), context.Collection);
            if (context.Index)
            {
                LuceneController.Instance.Add(new IndexableItemUser()
                {
                    Data = data,
                    User = user
                }, indexConfig);
                LuceneController.Instance.Commit();
            }
            Notify(context, data, "add");
        }

        public override void Update(DataSourceContext context, IDataItem item, Newtonsoft.Json.Linq.JToken data)
        {
            EnsureEditPermission(context);
            var schema = GetAlpaca(context, true, false, false)["schema"] as JObject;
            var user = (UserInfo)item.Item;
            if (IsAdministrator(user, context.PortalId))
            {
                throw new UnauthorizedAccessException("Not autorized to update Administrator users");
            }
            FillUser(data, schema, user);
            UserController.UpdateUser(context.PortalId, user);
            if (HasProperty(schema, "", "Approved"))
            {
                bool approved = (bool)(data["Approved"] as JValue).Value;
                if (approved != user.Membership.Approved)
                {
                    if (approved)
                    {
                        user.Membership.Approved = true;
                        UserController.UpdateUser(context.PortalId, user);
                        //Update User Roles if needed
                        if (!user.IsSuperUser && user.IsInRole("Unverified Users") && PortalSettings.Current.UserRegistration == (int)Globals.PortalRegistrationType.VerifiedRegistration)
                        {
                            UserController.ApproveUser(user);
                        }
                    }
                    else
                    {
                        user.Membership.Approved = false;
                    }
                }
            }
            UserController.UpdateUser(context.PortalId, user);
            if (HasProperty(schema, "", "Password") && data["Password"] != null)
            {
                string password = data["Password"].ToString();
                ChangePassword(user, password);
            }
            if (HasProperty(schema, "", "Username") && !string.IsNullOrEmpty(data["Username"]?.ToString()))
            {
                var userName = data["Username"].ToString();
                if (userName != user.Username)
                {
                    UpdateDisplayName(context, user);
                    try
                    {
                        //Update DisplayName to conform to Format
                        UserController.ChangeUsername(user.UserID, userName);
                    }
                    catch (Exception exc)
                    {
                        App.Services.Logger.Error($"Update of user {user.Username} failed with 'Username not valid' error");
                        throw new DataNotValidException(App.Services.Localizer.GetString("Username not valid") + " (2)", exc);
                    }
                }
            }
            FillProfile(data, schema, user, true);
            UpdateRoles(context, data, schema, user);

            var indexConfig = OpenContentUtils.GetIndexConfig(new FolderUri(context.TemplateFolder), context.Collection);
            if (context.Index)
            {
                LuceneController.Instance.Update(new IndexableItemUser()
                {
                    Data = data,
                    User = user
                }, indexConfig);
                LuceneController.Instance.Commit();
            }
            Notify(context, data, "update");
        }

        public override void Delete(DataSourceContext context, IDataItem item)
        {
            EnsureEditPermission(context);
            var user = (UserInfo)item.Item;
            if (IsAdministrator(user, context.PortalId))
            {
                throw new UnauthorizedAccessException("Not autorized to delete Administrator users");
            }
            UserController.DeleteUser(ref user, true, false);
            Notify(context, item.Data, "delete");
        }

        public List<IDataAction> GetActions(DataSourceContext context, IDataItem item)
        {
            var actions = new List<IDataAction>();
            if (item == null) return actions;

            var user = (UserInfo)item.Item;
            if (user.Membership.LockedOut)
            {
                actions.Add(new DefaultDataAction()
                {
                    Name = "unlock",
                    AfterExecute = "disable"
                });
            }
            return actions;
        }

        public override JToken Action(DataSourceContext context, string action, IDataItem item, JToken data)
        {
            if (action == "unlock")
            {
                EnsureEditPermission(context);
                var user = (UserInfo)item.Item;
                if (IsAdministrator(user, context.PortalId))
                {
                    throw new UnauthorizedAccessException("Not autorized to unlock Administrator users");
                }
                UserController.UnLockUser(user);
            }
            return null;
        }

        public IEnumerable<IIndexableItem> GetIndexableData(DataSourceContext context)
        {
            return UserController.GetUsers(true, false, context.PortalId).Cast<UserInfo>().
                     Where(u => !IsAdministrator(u, context.PortalId)).Select(u => new IndexableItemUser()
                     {
                         Data = ToData(u).Data,
                         User = u
                     });
        }

        #region private methods

        private static void ReIndexIfNeeded(int moduleid, int tabid, int portalId)
        {
            if (PortalSettings.Current == null) return; // we can not reindex even if we wanted, because we are not in a regular http context (maybe console? scheduler? ashx?)
            var currentUserCount = UserController.GetUserCountByPortal(portalId);
            var userCountAtLastIndex = DnnUtils.GetPortalSetting("UserCountAtLastIndex", 0);
            if (currentUserCount != userCountAtLastIndex)
            {
                // reindex module data
                var module = OpenContentModuleConfig.Create(moduleid, tabid, null);
                LuceneUtils.ReIndexModuleData(module);
                DnnUtils.SetPortalSetting("UserCountAtLastIndex", currentUserCount);
                App.Services.Logger.Info("DnnUsers reindexed");
            }
        }

        private static void UpdateRoles(DataSourceContext context, JToken data, JObject schema, UserInfo user)
        {
            if (HasProperty(schema, "", "Roles"))
            {
                List<string> rolesInSchema = new List<string>();
                var rolesSchema = Property(schema, "", "Roles");
                var rolesEnum = rolesSchema["enum"] as JArray;
                if (rolesEnum != null)
                {
                    rolesInSchema = rolesEnum.Select(r => r.Value<string>()).ToList();
                }

                var roles = data["Roles"] as JArray;
                if (roles == null) return; // no roles supplied: leave the user's roles untouched

                int adminRoleId = GetAdministratorRoleId(context.PortalId);

                // Resolve and validate all requested roles first, so nothing is changed when one of them is not allowed.
                var currentRoles = new HashSet<string>(user.Roles, StringComparer.OrdinalIgnoreCase);
                var rolesToAdd = new List<RoleInfo>();
                var requestedRoleNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var role in roles)
                {
                    string requestedName = role.ToString();
                    // GetRoleByName is case-insensitive and trims, so always continue with the resolved role
                    var roleInfo = RoleController.Instance.GetRoleByName(context.PortalId, requestedName);
                    if (roleInfo == null)
                    {
                        throw new DataNotValidException($"Role '{requestedName}' does not exist");
                    }
                    if (!requestedRoleNames.Add(roleInfo.RoleName)) continue;
                    if (currentRoles.Contains(roleInfo.RoleName)) continue; // already assigned, nothing to add

                    if (roleInfo.RoleID == adminRoleId || roleInfo.IsSystemRole)
                    {
                        throw new DataNotValidException($"Role '{roleInfo.RoleName}' can not be assigned");
                    }
                    if (!rolesInSchema.Any(r => string.Equals(r?.Trim(), roleInfo.RoleName, StringComparison.OrdinalIgnoreCase)))
                    {
                        throw new DataNotValidException($"Role '{roleInfo.RoleName}' is not allowed");
                    }
                    rolesToAdd.Add(roleInfo);
                }

                var rolesToRemove = user.Roles.Where(r => !requestedRoleNames.Contains(r)).ToList(); //@todo : enkel deze van het schema

                foreach (var roleInfo in rolesToAdd)
                {
                    RoleController.AddUserRole(user, roleInfo, PortalSettings.Current, RoleStatus.Approved, Null.NullDate, Null.NullDate, false, false);
                }
                foreach (var roleName in rolesToRemove)
                {
                    if (roleName != REGISTERED_USERS &&
                        (!rolesInSchema.Any() || rolesInSchema.Contains(roleName))
                       )
                    {
                        var roleInfo = RoleController.Instance.GetRoleByName(context.PortalId, roleName);
                        if (roleInfo == null || roleInfo.RoleID == adminRoleId || roleInfo.IsSystemRole) continue;
                        RoleController.DeleteUserRole(user, roleInfo, PortalSettings.Current, false);
                    }
                }
            }
        }

        private static int GetAdministratorRoleId(int portalId)
        {
            var portal = PortalController.Instance.GetPortal(portalId);
            return portal?.AdministratorRoleId ?? PortalSettings.Current.AdministratorRoleId;
        }

        /// <summary>
        /// Determines whether the user holds the portal's administrator role, by comparing role ids
        /// (role names can be matched in different ways, so names are not reliable).
        /// </summary>
        private static bool IsAdministrator(UserInfo user, int portalId)
        {
            if (user == null) return false;
            if (user.IsSuperUser) return true;
            int adminRoleId = GetAdministratorRoleId(portalId);
            return user.Roles.Any(name =>
            {
                var roleInfo = RoleController.Instance.GetRoleByName(portalId, name);
                return roleInfo != null && roleInfo.RoleID == adminRoleId;
            });
        }

        private static void EnsureEditPermission(DataSourceContext context)
        {
            var module = DnnUtils.GetDnnModule(context.TabId, context.ActiveModuleId);
            if (module == null || !ModulePermissionController.HasModuleAccess(SecurityAccessLevel.Edit, "CONTENT", module))
            {
                throw new UnauthorizedAccessException("Not authorized to manage users");
            }
        }

        private static void ChangePassword(UserInfo user, string password)
        {
            // Check New Password is Valid
            if (!UserController.ValidatePassword(password))
            {
                App.Services.Logger.Error($"Changing password of user {user.Username} failed with PasswordInvalid error");
                throw new DataNotValidException(App.Services.Localizer.GetString("PasswordInvalid"));
            }
            // Check New Password is not same as username or banned
            var settings = new MembershipPasswordSettings(user.PortalID);
            if (settings.EnableBannedList)
            {
                var m = new MembershipPasswordController();
                if (m.FoundBannedPassword(password) || user.Username == password)
                {
                    App.Services.Logger.Error($"Changing password of user {user.Username} failed with BannedPasswordUsed error");
                    throw new DataNotValidException(App.Services.Localizer.GetString("BannedPasswordUsed"));
                }
            }
            UserController.ResetAndChangePassword(user, password);
        }

        private static void FillProfile(JToken data, JObject schema, UserInfo user, bool withUpdate)
        {
            if (HasProperty(schema, "", "Profile"))
            {
                ProfileController pc = new ProfileController();
                var profile = data["Profile"] as JObject;
                var profileSchema = schema["properties"]["Profile"]["properties"] as JObject;
                foreach (var prop in profileSchema.Properties())
                {
                    if (user.Profile.GetProperty(prop.Name) != null)
                    {
                        if (profile[prop.Name] != null)
                        {
                            //if (prop.Name.ToLower() == "photourl")
                            //{
                            //    FileManager.Instance.GetFile(portalId, profile[prop.Name].ToString());
                            //    user.Profile.SetProfileProperty(prop.Name, profile[prop.Name].ToString());
                            //}
                            if (prop.Name.ToLower() == "photo")
                            {
                                //if (profile[prop.Name].Type == JTokenType.Object)
                                //{
                                //    user.Profile.SetProfileProperty(prop.Name, profile[prop.Name].ToString());
                                //}
                                //else
                                //{
                                user.Profile.SetProfileProperty(prop.Name, profile[prop.Name].ToString());
                                //}
                            }
                            else if (profile[prop.Name].Type == JTokenType.Date)
                            {
                                user.Profile.SetProfileProperty(prop.Name, profile[prop.Name].Value<DateTime>().ToString("yyyy-MM-ddThh:mm:ss"));
                            }
                            else if (profile[prop.Name].Type == JTokenType.Boolean)
                            {
                                user.Profile.SetProfileProperty(prop.Name, profile[prop.Name].Value<bool>().ToString());
                            }
                            else
                            {
                                user.Profile.SetProfileProperty(prop.Name, profile[prop.Name].ToString());
                            }
                        }
                        else
                        {
                            user.Profile.SetProfileProperty(prop.Name, "");
                        }
                    }
                }
                if (withUpdate) ProfileController.UpdateUserProfile(user);
            }
        }

        private static void FillUser(JToken data, JObject schema, UserInfo user)
        {
            if (HasProperty(schema, "", "DisplayName"))
            {
                user.DisplayName = data["DisplayName"]?.ToString() ?? "";
            }
            if (HasProperty(schema, "", "FirstName"))
            {
                user.FirstName = data["FirstName"]?.ToString() ?? "";
            }
            if (HasProperty(schema, "", "LastName"))
            {
                user.LastName = data["LastName"]?.ToString() ?? "";
            }
            if (HasProperty(schema, "", "Email"))
            {
                user.Email = data["Email"]?.ToString() ?? "";
            }
            if (HasProperty(schema, "", "PreferredLocale") && data["PreferredLocale"] != null)
            {
                user.Profile.PreferredLocale = data["PreferredLocale"].ToString();
            }
        }

        private static void UpdateDisplayName(DataSourceContext context, UserInfo user)
        {
            //Update DisplayName to conform to Format
            object setting = UserModuleBase.GetSetting(context.PortalId, "Security_DisplayNameFormat");
            if ((setting != null) && (!string.IsNullOrEmpty(Convert.ToString(setting))))
            {
                user.UpdateDisplayName(Convert.ToString(setting));
            }
        }

        private static bool HasProperty(JObject schema, string subobject, string property)
        {
            if (!string.IsNullOrEmpty(subobject))
            {
                schema = schema[subobject] as JObject;
            }
            if (schema == null || !(schema["properties"] is JObject)) return false;

            return ((JObject)schema["properties"]).Properties().Any(p => p.Name == property);

        }

        private static JObject Property(JObject schema, string subobject, string property)
        {
            if (!string.IsNullOrEmpty(subobject))
            {
                schema = schema[subobject] as JObject;
            }
            if (schema == null || !(schema["properties"] is JObject)) return null;

            var prop = ((JObject)schema["properties"]).Properties().FirstOrDefault(p => p.Name == property);
            if (prop == null)
            {
                return null;
            }
            return prop.Value as JObject;
        }

        private static void Notify(DataSourceContext context, JToken data, string action)
        {
            if (context.Options?["Notifications"] is JArray)
            {
                var notifData = new JObject();
                notifData["form"] = data.DeepClone();
                notifData["form"]["action"] = action;
                notifData["formSettings"] = new JObject();
                notifData["formSettings"] = context.Options;
                FormUtils.FormSubmit(notifData);
            }
        }

        #endregion
    }

    public class IndexableItemUser : IIndexableItem
    {
        public JToken Data { get; set; }
        public UserInfo User { get; set; }

        public IndexableItemUser()
        {

        }

        public string GetCreatedByUserId()
        {
            return User.CreatedByUserID.ToString();
        }

        public DateTime GetCreatedOnDate()
        {
            return User.CreatedOnDate;
        }

        public JToken GetData()
        {
            return Data;
        }

        public string GetId()
        {
            return User.UserID.ToString();
        }

        public string GetScope()
        {
            return "DnnUsers";
        }

        public string GetSource()
        {
            return Data.ToString();
        }
    }
}