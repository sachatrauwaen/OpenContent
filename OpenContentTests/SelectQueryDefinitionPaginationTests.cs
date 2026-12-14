using Microsoft.VisualStudio.TestTools.UnitTesting;
using Satrabel.OpenContent.Components.Datasource.Search;
using Satrabel.OpenContent.Components.Lucene;

namespace OpenContentTests
{
    [TestClass]
    public class SelectQueryDefinitionPaginationTests
    {
        [TestMethod]
        public void Client_PageSizeZero_ClampsDefaultToMax100()
        {
            var def = new SelectQueryDefinition().Build(new Select { PageSize = 0 }, PaginationLimits.Client);
            Assert.AreEqual(100, def.PageSize);
        }

        [TestMethod]
        public void Client_NegativePageSize_ClampsToOne()
        {
            var def = new SelectQueryDefinition().Build(new Select { PageSize = -5 }, PaginationLimits.Client);
            Assert.AreEqual(1, def.PageSize);
        }

        [TestMethod]
        public void Client_HugePageSize_ClampsTo100()
        {
            var def = new SelectQueryDefinition().Build(new Select { PageSize = 5000 }, PaginationLimits.Client);
            Assert.AreEqual(100, def.PageSize);
        }

        [TestMethod]
        public void Client_PageIndexNegative_ClampsToZero()
        {
            var def = new SelectQueryDefinition().Build(new Select { PageIndex = -1 }, PaginationLimits.Client);
            Assert.AreEqual(0, def.PageIndex);
        }

        [TestMethod]
        public void Client_PageIndexHuge_ClampsTo1000()
        {
            var def = new SelectQueryDefinition().Build(new Select { PageIndex = 9999 }, PaginationLimits.Client);
            Assert.AreEqual(1000, def.PageIndex);
        }

        [TestMethod]
        public void Client_IntMaxValues_DoNotThrow_AndClamp()
        {
            var select = new Select { PageSize = int.MaxValue, PageIndex = int.MaxValue };
            var def = new SelectQueryDefinition().Build(select, PaginationLimits.Client);
            Assert.AreEqual(100, def.PageSize);
            Assert.AreEqual(1000, def.PageIndex);
        }

        [TestMethod]
        public void Export_Allows100000AtPageZero()
        {
            var def = new SelectQueryDefinition().Build(
                new Select { PageSize = 100000, PageIndex = 0 },
                PaginationLimits.Export);
            Assert.AreEqual(100000, def.PageSize);
            Assert.AreEqual(0, def.PageIndex);
        }

        [TestMethod]
        public void Export_PageIndexAboveZero_ClampsToZero()
        {
            var def = new SelectQueryDefinition().Build(
                new Select { PageSize = 100000, PageIndex = 5 },
                PaginationLimits.Export);
            Assert.AreEqual(100000, def.PageSize);
            Assert.AreEqual(0, def.PageIndex);
        }

        [TestMethod]
        public void Build_DefaultLimitsUsesClientProfile()
        {
            var def = new SelectQueryDefinition().Build(new Select { PageSize = 500 });
            Assert.AreEqual(100, def.PageSize);
        }
    }
}