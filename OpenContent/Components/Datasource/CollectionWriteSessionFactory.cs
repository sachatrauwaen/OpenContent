using Satrabel.OpenContent.Components.Dnn;

namespace Satrabel.OpenContent.Components.Datasource
{
    internal sealed class CollectionWriteSession
    {
        internal IDataSource DataSource { get; }
        internal DataSourceContext DataContext { get; }
        internal IDataItem Item { get; }

        internal CollectionWriteSession(IDataSource dataSource, DataSourceContext context, IDataItem item)
        {
            DataSource = dataSource;
            DataContext = context;
            Item = item;
        }
    }

    internal static class CollectionWriteSessionFactory
    {
        internal static CollectionWriteSession Create(
            OpenContentModuleConfig module, string collection, string id, bool loadItem)
        {
            var dataSource = DataSourceManager.GetDataSource(module.Settings.Manifest.DataSource);
            var context = OpenContentUtils.CreateDataContext(module, module.UserId);
            context.Collection = collection;

            IDataItem item = null;
            if (loadItem)
            {
                context.Single = !module.IsListMode();
                if (context.Single || id != null)
                    item = dataSource.Get(context, context.Single ? null : id);
            }

            if (!OpenContentCollectionAccess.HasCollectionEditAccess(module, collection, item?.CreatedByUserId ?? -1))
                return null;

            return new CollectionWriteSession(dataSource, context, item);
        }
    }
}
