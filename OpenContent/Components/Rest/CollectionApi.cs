using System.Net;
using System.Net.Http;
using Satrabel.OpenContent.Components.Datasource;
using Satrabel.OpenContent.Components.Dnn;
using Satrabel.OpenContent.Components.Manifest;

namespace Satrabel.OpenContent.Components.Rest
{
    internal static class CollectionApi
    {
        internal static HttpResponseMessage TryReadCollection(
            this HttpRequestMessage request, OpenContentModuleConfig module, string entity,
            out string collection, CollectionSource source = CollectionSource.Entity)
        {
            collection = CollectionResolver.Resolve(module.Settings, entity, source);
            if (collection == null)
                return request.CreateResponse(HttpStatusCode.NotFound);

            return OpenContentCollectionAccess.HasCollectionViewAccess(module, collection)
                ? null
                : request.CreateResponse(HttpStatusCode.Unauthorized);
        }

        internal static HttpResponseMessage TryBeginCollectionWrite(
            this HttpRequestMessage request, OpenContentModuleConfig module, string entity,
            string id, bool loadItem, out CollectionWriteSession session,
            CollectionSource source = CollectionSource.Entity)
        {
            session = null;
            var collection = CollectionResolver.Resolve(module.Settings, entity, source);
            if (collection == null)
                return request.CreateResponse(HttpStatusCode.NotFound);

            session = CollectionWriteSessionFactory.Create(module, collection, id, loadItem);
            return session == null ? request.CreateResponse(HttpStatusCode.Unauthorized) : null;
        }
    }
}
