using System.Runtime.CompilerServices;
using sevmciltcore;

namespace System.Text
{
    /// <summary>Like String, it counts bytes of UTF-8, which equals .NET for ASCII text only.</summary>
    public sealed class StringBuilder
    {
        private byte[] buffer;
        private int length;

        public StringBuilder() : this(16) { }

        public StringBuilder(int capacity)
        {
            if (capacity < 0)
                SevmRuntime.ArgumentOutOfRange("capacity");
            buffer = new byte[capacity == 0 ? 16 : capacity];
        }

        public StringBuilder(string value) : this(value == null ? 16 : value.Length + 16) { Append(value); }

        public int Capacity => buffer.Length;

        /// <summary>A longer length adds NUL characters.</summary>
        public int Length
        {
            get => length;
            set
            {
                if (value < 0)
                    SevmRuntime.ArgumentOutOfRange("value");
                if (value > length)
                {
                    Reserve(value - length);
                    for (int i = length; i < value; i++)
                        buffer[i] = 0;
                }
                length = value;
            }
        }

        /// <summary>Only characters below 0x80 can be stored, because others take several bytes.</summary>
        [IndexerName("Chars")]
        public char this[int index]
        {
            get
            {
                if (index < 0 || index >= length)
                    SevmRuntime.IndexOutOfRange();
                return (char)buffer[index];
            }
            set
            {
                if (index < 0 || index >= length)
                    SevmRuntime.ArgumentOutOfRange("index");
                if (value >= 0x80)
                    SevmRuntime.ArgumentOutOfRange("value");
                buffer[index] = (byte)value;
            }
        }

        private void Reserve(int more)
        {
            if (more <= buffer.Length - length)
                return;
            if (more > Int32.MaxValue - length)
                SevmRuntime.OutOfMemory();
            int size = buffer.Length > Int32.MaxValue / 2 ? Int32.MaxValue : buffer.Length * 2;
            byte[] old = buffer, larger = new byte[size < length + more ? length + more : size];
            Memory.Copy(Memory.DataOf(old), Memory.DataOf(larger), (ulong)length);
            buffer = larger;
            Memory.Free(old);
        }

        public StringBuilder Append(string value) => Insert(length, value);

        public StringBuilder Append(char value)
        {
            if (value < 0x80)
            {
                Reserve(1);
                buffer[length++] = (byte)value;
                return this;
            }
            return AppendTemporary(value.ToString());
        }

        public StringBuilder Append(Rune value)
        {
            Globalization.Unicode.Append(this, value.Value);
            return this;
        }

        internal void AppendByte(int value)
        {
            Reserve(1);
            buffer[length++] = (byte)value;
        }

        public StringBuilder Append(char value, int repeatCount)
        {
            if (repeatCount < 0)
                SevmRuntime.ArgumentOutOfRange("repeatCount");
            for (int i = 0; i < repeatCount; i++)
                Append(value);
            return this;
        }

        public StringBuilder Append(string value, int startIndex, int count)
        {
            if (value == null)
            {
                if (startIndex != 0 || count != 0)
                    SevmRuntime.ArgumentNull("value");
                return this;
            }
            if (startIndex < 0 || startIndex > value.Length)
                SevmRuntime.ArgumentOutOfRange("startIndex");
            if (count < 0 || count > value.Length - startIndex)
                SevmRuntime.ArgumentOutOfRange("count");
            Reserve(count);
            Memory.Copy(Memory.DataOf(value) + startIndex, Memory.DataOf(buffer) + length, (ulong)count);
            length += count;
            return this;
        }

        private StringBuilder AppendTemporary(string s)
        {
            Append(s);
            Memory.Free(s);
            return this;
        }

        public StringBuilder Append(bool value) => Append(value ? "True" : "False");
        public StringBuilder Append(int value) => AppendTemporary(value.ToString());
        public StringBuilder Append(uint value) => AppendTemporary(value.ToString());
        public StringBuilder Append(long value) => AppendTemporary(value.ToString());
        public StringBuilder Append(ulong value) => AppendTemporary(value.ToString());
        public StringBuilder Append(float value) => AppendTemporary(value.ToString());
        public StringBuilder Append(double value) => AppendTemporary(value.ToString());
        public StringBuilder Append(object value) => value == null ? this : Append(value.ToString());

        public StringBuilder AppendFormat(string format, params object[] args)
        {
            SevmRuntime.AppendFormat(this, format, args);
            return this;
        }

        public StringBuilder AppendFormat(string format, object arg0) => AppendFormat(format, new[] { arg0 });
        public StringBuilder AppendFormat(string format, object arg0, object arg1) => AppendFormat(format, new[] { arg0, arg1 });
        public StringBuilder AppendFormat(string format, object arg0, object arg1, object arg2) => AppendFormat(format, new[] { arg0, arg1, arg2 });
        public StringBuilder AppendFormat(IFormatProvider provider, string format, params object[] args) => AppendFormat(format, args);

        public StringBuilder AppendLine() => Append('\n');
        public StringBuilder AppendLine(string value) => Append(value).Append('\n');

        public StringBuilder Insert(int index, string value)
        {
            if (index < 0 || index > length)
                SevmRuntime.ArgumentOutOfRange("index");
            if (value == null)
                return this;
            Reserve(value.Length);
            MemPtr at = Memory.DataOf(buffer) + index;
            Memory.Copy(at, at + value.Length, (ulong)(length - index));
            Memory.Copy(Memory.DataOf(value), at, (ulong)value.Length);
            length += value.Length;
            return this;
        }

        public StringBuilder Remove(int startIndex, int length)
        {
            if (startIndex < 0 || startIndex > this.length)
                SevmRuntime.ArgumentOutOfRange("startIndex");
            if (length < 0 || length > this.length - startIndex)
                SevmRuntime.ArgumentOutOfRange("length");
            MemPtr at = Memory.DataOf(buffer) + startIndex;
            Memory.Copy(at + length, at, (ulong)(this.length - startIndex - length));
            this.length -= length;
            return this;
        }

        public StringBuilder Clear()
        {
            length = 0;
            return this;
        }

        public override string ToString() => ToString(0, length);

        public string ToString(int startIndex, int length)
        {
            if (startIndex < 0 || startIndex > this.length)
                SevmRuntime.ArgumentOutOfRange("startIndex");
            if (length < 0 || length > this.length - startIndex)
                SevmRuntime.ArgumentOutOfRange("length");
            if (length == 0)
                return "";
            MemPtr s = String.Allocate(length);
            Memory.Copy(Memory.DataOf(buffer) + startIndex, s + 4, (ulong)length);
            return Memory.AsString(s);
        }
    }
}
