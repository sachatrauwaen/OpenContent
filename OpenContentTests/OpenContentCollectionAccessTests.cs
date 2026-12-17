using Newtonsoft.Json.Linq;
using Satrabel.OpenContent.Components.Datasource;
using Satrabel.OpenContent.Components.Dnn;
using Satrabel.OpenContent.Components.Manifest;
using Xunit;

namespace OpenContentTests
{
    public class OpenContentCollectionAccessTests
    {
        [Fact]
        public void GetCollectionEditRole_CollectionOverride_UsesItsOwnRoleAndExplicitFalse()
        {
            var manifest = new Manifest
            {
                EditRole = "Editors",
                EditRoleAllItems = true,
                Permissions = JObject.Parse(@"{
                    'collections': {
                        'Products': { 'editRole': 'Authors', 'editRoleAllItems': false, 'viewRole': 'Readers' }
                    }
                }")
            };

            Assert.Equal("Authors", manifest.GetCollectionEditRole("products"));
            Assert.False(manifest.GetCollectionEditRoleAllItems("PRODUCTS"));
            Assert.Equal("Readers", manifest.GetCollectionViewRole("Products"));
        }

        [Fact]
        public void GetCollectionEditRole_NoCollectionSettings_InheritsManifestDefaults()
        {
            var manifest = new Manifest { EditRole = "Editors", EditRoleAllItems = true };

            Assert.Equal("Editors", manifest.GetCollectionEditRole("Products"));
            Assert.True(manifest.GetCollectionEditRoleAllItems("Products"));
            Assert.Null(manifest.GetCollectionViewRole("Products"));
        }

        [Theory]
        [InlineData(10, true)]
        [InlineData(20, true)]
        [InlineData(30, false)]
        public void CanReadCollectionInContext_SharedModule_UsesViewOrDataModule(
            int editableModule, bool expected)
        {
            var context = new DataSourceContext
            {
                Collection = "Submissions",
                TabId = 7,
                ActiveModuleId = 10,
                ModuleId = 20
            };

            var result = OpenContentCollectionAccess.CanReadCollectionInContext(
                context, (tab, module) => module == editableModule && (module == 10 ? tab == 7 : tab == -1));

            Assert.Equal(expected, result);
        }

        [Fact]
        public void CanReadCollectionInContext_SameModule_EvaluatesModuleOnce()
        {
            var context = new DataSourceContext { Collection = "submissions", ActiveModuleId = 10, ModuleId = 10 };
            var calls = 0;

            var result = OpenContentCollectionAccess.CanReadCollectionInContext(context, (tab, module) =>
            {
                calls++;
                return false;
            });

            Assert.False(result);
            Assert.Equal(1, calls);
        }
    }
}
