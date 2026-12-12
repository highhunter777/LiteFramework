using System;

namespace LiteFramework.Entity.Core
{
    /// <summary>以编号和代次标识一次实体生成。</summary>
    public readonly struct EntityHandle : IEquatable<EntityHandle>
    {
        public EntityHandle(int id, int generation)
        {
            if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
            if (generation <= 0) throw new ArgumentOutOfRangeException(nameof(generation));
            Id = id;
            Generation = generation;
        }

        public int Id { get; }
        public int Generation { get; }
        public bool IsValid => Id > 0 && Generation > 0;

        public bool Equals(EntityHandle other) => Id == other.Id && Generation == other.Generation;
        public override bool Equals(object obj) => obj is EntityHandle other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Id, Generation);
        public static bool operator ==(EntityHandle left, EntityHandle right) => left.Equals(right);
        public static bool operator !=(EntityHandle left, EntityHandle right) => !left.Equals(right);
    }
}
