#nullable enable

using System;
using System.Threading;
using UnityEngine;

namespace CyanStars.Utils.ScrollRectEx
{
    public readonly struct VirtualScrollItem : IEquatable<VirtualScrollItem>
    {
        private static int nextId;

        private readonly int Id; // 判断相等性的自增 ID
        internal readonly GameObject Prefab; // 物体预制体
        internal readonly Vector2 Position; // 此物体相对于 content 轴心的位置
        internal readonly string OwnerLayerName; // 此物体属于哪个层级（父物体）

        public VirtualScrollItem(GameObject prefab, Vector2 position, string ownerLayerName)
        {
            if (prefab == null)
                throw new ArgumentNullException(nameof(prefab));

            ValidateLayerName(ownerLayerName);

            Id = Interlocked.Increment(ref nextId);
            Prefab = prefab;
            OwnerLayerName = ownerLayerName;
            Position = position;
        }

        internal static void ValidateLayerName(string ownerLayerName)
        {
            if (ownerLayerName == null || (ownerLayerName.Length > 0 && string.IsNullOrWhiteSpace(ownerLayerName)))
                throw new NotSupportedException("Owner layer name can't be null or whitespace.");
        }

        public bool Equals(VirtualScrollItem other)
        {
            return Id == other.Id;
        }

        public override bool Equals(object? obj)
        {
            return obj is VirtualScrollItem other && Equals(other);
        }

        public override int GetHashCode()
        {
            return Id;
        }

        public static bool operator ==(VirtualScrollItem left, VirtualScrollItem right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(VirtualScrollItem left, VirtualScrollItem right)
        {
            return !left.Equals(right);
        }
    }
}
