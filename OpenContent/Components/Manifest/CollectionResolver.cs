using System;
using System.Collections.Generic;

namespace Satrabel.OpenContent.Components.Manifest
{
    internal enum CollectionSource
    {
        Entity,
        LegacyRead,
        LegacyWrite
    }

    internal static class CollectionResolver
    {
        internal const string Submissions = "Submissions";

        internal static bool IsReserved(string name)
        {
            return Matches(name, Submissions);
        }

        internal static string Resolve(OpenContentSettings settings, string entity, CollectionSource source)
        {
            return Resolve(settings.Manifest, settings.Template, App.Config.DefaultCollection, entity, source);
        }

        internal static string Resolve(
            Manifest manifest, TemplateManifest template, string defaultName, string entity, CollectionSource source)
        {
            if (string.IsNullOrWhiteSpace(entity) || IsReserved(entity))
                return null;

            // REST v1 uses the entity as a response key, not as a storage selector.
            var primary = string.IsNullOrEmpty(template?.Collection) ? defaultName : template.Collection;
            string name;
            switch (source)
            {
                case CollectionSource.LegacyRead:
                    name = defaultName;
                    break;
                case CollectionSource.LegacyWrite:
                    name = primary;
                    break;
                case CollectionSource.Entity:
                    name = entity;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(source));
            }

            if (IsReserved(name))
                return null;

            var declared = Matches(name, primary) ? primary : FindName(manifest?.Collections, name)
                ?? FindName(template?.Main?.Model, name)
                ?? FindName(template?.Detail?.Model, name);

            if (declared == null && template?.Views != null)
            {
                foreach (var view in template.Views.Values)
                    declared = FirstOrdinal(declared, FindName(view?.Model, name));
            }

            // The default collection has a distinct ID format and index scope.
            return declared != null && Matches(declared, defaultName) ? defaultName : declared;
        }

        private static string FindName<T>(Dictionary<string, T> declarations, string name)
        {
            if (declarations == null)
                return null;

            string match = null;
            foreach (var key in declarations.Keys)
            {
                if (Matches(key, name))
                    match = FirstOrdinal(match, key);
            }
            return match;
        }

        private static string FirstOrdinal(string left, string right)
        {
            return left == null || (right != null && string.CompareOrdinal(right, left) < 0) ? right : left;
        }

        private static bool Matches(string left, string right)
        {
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }
    }
}
