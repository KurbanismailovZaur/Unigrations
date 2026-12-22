using System;

namespace Unigrations
{
    /// <summary>Версия корневого JSON-объекта. Для каждого перехода нужен метод Migrate_N.</summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class MigratableAttribute : Attribute
    {
        public int Version { get; }

        public MigratableAttribute(int version) => Version = version;
    }
}
