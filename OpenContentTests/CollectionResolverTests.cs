using System.Collections.Generic;
using Satrabel.OpenContent.Components;
using Satrabel.OpenContent.Components.Manifest;
using Xunit;

namespace OpenContentTests
{
    public class CollectionResolverTests
    {
        private readonly Manifest manifest = new Manifest();
        private readonly TemplateManifest template = new TemplateManifest();

        [Fact]
        public void AdditionalDataDefined_NoDefinitions_AllowsCollectionFallback()
        {
            Assert.False(manifest.AdditionalDataDefined("Items"));
            Assert.Equal("Items", Resolve("Items"));
        }

        [Fact]
        public void AdditionalDataDefined_ExistingKey_PreservesCaseInsensitiveLookup()
        {
            manifest.AdditionalDataDefinition = new Dictionary<string, AdditionalDataManifest>
            {
                ["Regions"] = new AdditionalDataManifest()
            };

            Assert.True(manifest.AdditionalDataDefined());
            Assert.True(manifest.AdditionalDataDefined("regions"));
            Assert.False(manifest.AdditionalDataDefined("Items"));
        }

        [Theory]
        [InlineData("Articles")]
        [InlineData("Alias")]
        public void Resolve_LegacyAlias_UsesDefaultForReadsAndPrimaryForWrites(string entity)
        {
            template.Collection = "Products";
            template.Main = Model("Items", "Articles");

            Assert.Equal("Items", Resolve(entity, CollectionSource.LegacyRead));
            Assert.Equal("Products", Resolve(entity, CollectionSource.LegacyWrite));
        }

        [Fact]
        public void Resolve_LegacyReadWithoutDeclaredDefault_DoesNotRedirectToAnotherCollection()
        {
            template.Collection = "Products";

            Assert.Null(Resolve("Products", CollectionSource.LegacyRead));
        }

        [Theory]
        [InlineData("items")]
        [InlineData("ITEMS")]
        [InlineData("Items")]
        public void Resolve_DefaultWithMixedModelCasing_PreservesNumericIndexScope(string key)
        {
            template.Main = Model(key);

            var collection = Resolve("items");

            Assert.Equal("Items", collection);
            Assert.Equal("42", OpenContentInfo.GetScope(42, collection));
        }

        [Fact]
        public void Resolve_SeveralDeclarations_PrefersPrimaryThenManifestThenModel()
        {
            template.Collection = "Products";
            manifest.Collections = new Dictionary<string, CollectionDefManifest>
            {
                ["PRODUCTS"] = new CollectionDefManifest(),
                ["Categories"] = new CollectionDefManifest()
            };
            template.Main = Model("products", "categories", "Articles");
            template.Detail = Model("Related");

            Assert.Equal("Products", Resolve("products"));
            Assert.Equal("Categories", Resolve("CATEGORIES"));
            Assert.Equal("Articles", Resolve("articles"));
            Assert.Equal("Related", Resolve("related"));
        }

        [Theory]
        [InlineData("news", "News")]
        [InlineData("News", "news")]
        public void Resolve_ConflictingViewNames_IsIndependentOfViewOrder(string first, string second)
        {
            template.Views = new Dictionary<string, TemplateFiles>
            {
                ["first"] = Model(first),
                ["second"] = Model(second)
            };

            Assert.Equal("News", Resolve("NEWS"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData(" ")]
        [InlineData("Unknown")]
        [InlineData("sUbMiSsIoNs")]
        public void Resolve_InvalidEntity_ReturnsNoCollection(string entity)
        {
            template.Main = Model("Submissions");

            Assert.Null(Resolve(entity));
        }

        [Fact]
        public void Resolve_LegacyWriteWithReservedPrimary_ReturnsNoCollection()
        {
            template.Collection = "Submissions";

            Assert.Null(Resolve("Alias", CollectionSource.LegacyWrite));
        }

        private string Resolve(string entity, CollectionSource source = CollectionSource.Entity)
        {
            return CollectionResolver.Resolve(manifest, template, "Items", entity, source);
        }

        private static TemplateFiles Model(params string[] names)
        {
            var model = new Dictionary<string, CollectionManifest>();
            foreach (var name in names)
                model.Add(name, new CollectionManifest());

            return new TemplateFiles { Model = model };
        }
    }
}
