using System;

namespace LiteFramework.UI.Ugui
{
    /// <summary>描述循环列表中某个复用槽位及其内容坐标。</summary>
    public readonly struct RecycledListSlot
    {
        public RecycledListSlot(int poolIndex, int itemIndex, float x, float y)
        {
            PoolIndex = poolIndex;
            ItemIndex = itemIndex;
            X = x;
            Y = y;
        }

        public int PoolIndex { get; }
        public int ItemIndex { get; }
        public float X { get; }
        public float Y { get; }
    }

    /// <summary>以纯 C# 计算纵向、横向和网格列表的可见槽位。</summary>
    public sealed class RecycledListViewport
    {
        public RecycledListViewport(bool vertical, int columns, int rows, float itemWidth, float itemHeight,
            float spacingX, float spacingY, int buffer)
        {
            if (columns < 1) throw new ArgumentOutOfRangeException(nameof(columns));
            if (rows < 1) throw new ArgumentOutOfRangeException(nameof(rows));
            if (itemWidth <= 0f) throw new ArgumentOutOfRangeException(nameof(itemWidth));
            if (itemHeight <= 0f) throw new ArgumentOutOfRangeException(nameof(itemHeight));
            if (buffer < 0) throw new ArgumentOutOfRangeException(nameof(buffer));
            Vertical = vertical;
            Columns = vertical ? columns : 1;
            Rows = vertical ? 1 : rows;
            ItemWidth = itemWidth;
            ItemHeight = itemHeight;
            SpacingX = spacingX;
            SpacingY = spacingY;
            Buffer = buffer;
        }

        public bool Vertical { get; }
        public int Columns { get; }
        public int Rows { get; }
        public float ItemWidth { get; }
        public float ItemHeight { get; }
        public float SpacingX { get; }
        public float SpacingY { get; }
        public int Buffer { get; }

        public int GetPoolSize(float viewportWidth, float viewportHeight)
        {
            int tracks = Vertical
                ? (int)Math.Ceiling(viewportHeight / (ItemHeight + SpacingY)) + Buffer * 2
                : (int)Math.Ceiling(viewportWidth / (ItemWidth + SpacingX)) + Buffer * 2;
            return Math.Max(0, tracks) * (Vertical ? Columns : Rows);
        }

        public int GetFirstVisible(int itemCount, float offset)
        {
            if (itemCount <= 0) return 0;
            int track = Math.Max(0, (int)Math.Floor(Math.Max(0f, offset) /
                (Vertical ? ItemHeight + SpacingY : ItemWidth + SpacingX)) - Buffer);
            return Math.Min(itemCount, track * (Vertical ? Columns : Rows));
        }

        public int GetLastVisible(int itemCount, float viewportWidth, float viewportHeight, float offset)
        {
            if (itemCount <= 0) return -1;
            int first = GetFirstVisible(itemCount, offset);
            int tracks = Vertical
                ? (int)Math.Ceiling(viewportHeight / (ItemHeight + SpacingY)) + Buffer * 2 + 1
                : (int)Math.Ceiling(viewportWidth / (ItemWidth + SpacingX)) + Buffer * 2 + 1;
            return Math.Min(itemCount - 1, first + tracks * (Vertical ? Columns : Rows) - 1);
        }

        public RecycledListSlot GetSlot(int poolIndex, int itemIndex)
        {
            int column = Vertical ? itemIndex % Columns : itemIndex / Rows;
            int row = Vertical ? itemIndex / Columns : itemIndex % Rows;
            return new RecycledListSlot(poolIndex, itemIndex, column * (ItemWidth + SpacingX),
                -row * (ItemHeight + SpacingY));
        }

        public float GetContentLength(int itemCount)
        {
            if (itemCount <= 0) return 0f;
            int tracks = Vertical ? (itemCount + Columns - 1) / Columns : (itemCount + Rows - 1) / Rows;
            return Vertical
                ? tracks * ItemHeight + Math.Max(0, tracks - 1) * SpacingY
                : tracks * ItemWidth + Math.Max(0, tracks - 1) * SpacingX;
        }
    }
}
