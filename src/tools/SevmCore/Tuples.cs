namespace System
{
    /// <summary>What `Tuple` and `ValueTuple` with 8 parts call for the last one, which is a tuple itself.</summary>
    internal interface ITupleRest
    {
        /// <summary>The parts and the closing bracket.</summary>
        string Text();
    }

    /* The types with 1 to 8 parts are all the same. */

    public struct ValueTuple<T1> : IEquatable<ValueTuple<T1>>, IComparable, IComparable<ValueTuple<T1>>, ITupleRest
    {
        public T1 Item1;

        public ValueTuple(T1 item1)
        {
            Item1 = item1;
        }

        public bool Equals(ValueTuple<T1> other) => SevmRuntime.AreEqual(Item1, other.Item1);
        public override bool Equals(object obj) => obj is ValueTuple<T1> other && Equals(other);

        public int CompareTo(ValueTuple<T1> other)
        {
            return SevmRuntime.Compare(Item1, other.Item1);
        }

        int IComparable.CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is ValueTuple<T1>))
                throw new ArgumentException("The parameter must be a tuple of the same type.");
            return CompareTo((ValueTuple<T1>)obj);
        }

        public override int GetHashCode()
        {
            int h = SevmRuntime.HashOf(Item1);
            return h;
        }

        public override string ToString() => "(" + Text();
        private string Text() => SevmRuntime.TextOf(Item1) + ")";
        string ITupleRest.Text() => Text();
    }

    public struct ValueTuple<T1, T2> : IEquatable<ValueTuple<T1, T2>>, IComparable, IComparable<ValueTuple<T1, T2>>, ITupleRest
    {
        public T1 Item1;
        public T2 Item2;

        public ValueTuple(T1 item1, T2 item2)
        {
            Item1 = item1;
            Item2 = item2;
        }

        public bool Equals(ValueTuple<T1, T2> other) => SevmRuntime.AreEqual(Item1, other.Item1) && SevmRuntime.AreEqual(Item2, other.Item2);
        public override bool Equals(object obj) => obj is ValueTuple<T1, T2> other && Equals(other);

        public int CompareTo(ValueTuple<T1, T2> other)
        {
            int c = SevmRuntime.Compare(Item1, other.Item1);
            return c != 0 ? c : SevmRuntime.Compare(Item2, other.Item2);
        }

        int IComparable.CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is ValueTuple<T1, T2>))
                throw new ArgumentException("The parameter must be a tuple of the same type.");
            return CompareTo((ValueTuple<T1, T2>)obj);
        }

        public override int GetHashCode()
        {
            int h = SevmRuntime.HashOf(Item1);
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item2));
            return h;
        }

        public override string ToString() => "(" + Text();
        private string Text() => SevmRuntime.TextOf(Item1) + ", " + SevmRuntime.TextOf(Item2) + ")";
        string ITupleRest.Text() => Text();
    }

    public struct ValueTuple<T1, T2, T3> : IEquatable<ValueTuple<T1, T2, T3>>, IComparable, IComparable<ValueTuple<T1, T2, T3>>, ITupleRest
    {
        public T1 Item1;
        public T2 Item2;
        public T3 Item3;

        public ValueTuple(T1 item1, T2 item2, T3 item3)
        {
            Item1 = item1;
            Item2 = item2;
            Item3 = item3;
        }

        public bool Equals(ValueTuple<T1, T2, T3> other) => SevmRuntime.AreEqual(Item1, other.Item1) && SevmRuntime.AreEqual(Item2, other.Item2) && SevmRuntime.AreEqual(Item3, other.Item3);
        public override bool Equals(object obj) => obj is ValueTuple<T1, T2, T3> other && Equals(other);

        public int CompareTo(ValueTuple<T1, T2, T3> other)
        {
            int c = SevmRuntime.Compare(Item1, other.Item1);
            if (c == 0)
                c = SevmRuntime.Compare(Item2, other.Item2);
            return c != 0 ? c : SevmRuntime.Compare(Item3, other.Item3);
        }

        int IComparable.CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is ValueTuple<T1, T2, T3>))
                throw new ArgumentException("The parameter must be a tuple of the same type.");
            return CompareTo((ValueTuple<T1, T2, T3>)obj);
        }

        public override int GetHashCode()
        {
            int h = SevmRuntime.HashOf(Item1);
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item2));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item3));
            return h;
        }

        public override string ToString() => "(" + Text();
        private string Text() => SevmRuntime.TextOf(Item1) + ", " + SevmRuntime.TextOf(Item2) + ", " + SevmRuntime.TextOf(Item3) + ")";
        string ITupleRest.Text() => Text();
    }

    public struct ValueTuple<T1, T2, T3, T4> : IEquatable<ValueTuple<T1, T2, T3, T4>>, IComparable, IComparable<ValueTuple<T1, T2, T3, T4>>, ITupleRest
    {
        public T1 Item1;
        public T2 Item2;
        public T3 Item3;
        public T4 Item4;

        public ValueTuple(T1 item1, T2 item2, T3 item3, T4 item4)
        {
            Item1 = item1;
            Item2 = item2;
            Item3 = item3;
            Item4 = item4;
        }

        public bool Equals(ValueTuple<T1, T2, T3, T4> other) => SevmRuntime.AreEqual(Item1, other.Item1) && SevmRuntime.AreEqual(Item2, other.Item2) && SevmRuntime.AreEqual(Item3, other.Item3) && SevmRuntime.AreEqual(Item4, other.Item4);
        public override bool Equals(object obj) => obj is ValueTuple<T1, T2, T3, T4> other && Equals(other);

        public int CompareTo(ValueTuple<T1, T2, T3, T4> other)
        {
            int c = SevmRuntime.Compare(Item1, other.Item1);
            if (c == 0)
                c = SevmRuntime.Compare(Item2, other.Item2);
            if (c == 0)
                c = SevmRuntime.Compare(Item3, other.Item3);
            return c != 0 ? c : SevmRuntime.Compare(Item4, other.Item4);
        }

        int IComparable.CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is ValueTuple<T1, T2, T3, T4>))
                throw new ArgumentException("The parameter must be a tuple of the same type.");
            return CompareTo((ValueTuple<T1, T2, T3, T4>)obj);
        }

        public override int GetHashCode()
        {
            int h = SevmRuntime.HashOf(Item1);
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item2));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item3));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item4));
            return h;
        }

        public override string ToString() => "(" + Text();
        private string Text() => SevmRuntime.TextOf(Item1) + ", " + SevmRuntime.TextOf(Item2) + ", " + SevmRuntime.TextOf(Item3) + ", " + SevmRuntime.TextOf(Item4) + ")";
        string ITupleRest.Text() => Text();
    }

    public struct ValueTuple<T1, T2, T3, T4, T5> : IEquatable<ValueTuple<T1, T2, T3, T4, T5>>, IComparable, IComparable<ValueTuple<T1, T2, T3, T4, T5>>, ITupleRest
    {
        public T1 Item1;
        public T2 Item2;
        public T3 Item3;
        public T4 Item4;
        public T5 Item5;

        public ValueTuple(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5)
        {
            Item1 = item1;
            Item2 = item2;
            Item3 = item3;
            Item4 = item4;
            Item5 = item5;
        }

        public bool Equals(ValueTuple<T1, T2, T3, T4, T5> other) => SevmRuntime.AreEqual(Item1, other.Item1) && SevmRuntime.AreEqual(Item2, other.Item2) && SevmRuntime.AreEqual(Item3, other.Item3) && SevmRuntime.AreEqual(Item4, other.Item4) && SevmRuntime.AreEqual(Item5, other.Item5);
        public override bool Equals(object obj) => obj is ValueTuple<T1, T2, T3, T4, T5> other && Equals(other);

        public int CompareTo(ValueTuple<T1, T2, T3, T4, T5> other)
        {
            int c = SevmRuntime.Compare(Item1, other.Item1);
            if (c == 0)
                c = SevmRuntime.Compare(Item2, other.Item2);
            if (c == 0)
                c = SevmRuntime.Compare(Item3, other.Item3);
            if (c == 0)
                c = SevmRuntime.Compare(Item4, other.Item4);
            return c != 0 ? c : SevmRuntime.Compare(Item5, other.Item5);
        }

        int IComparable.CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is ValueTuple<T1, T2, T3, T4, T5>))
                throw new ArgumentException("The parameter must be a tuple of the same type.");
            return CompareTo((ValueTuple<T1, T2, T3, T4, T5>)obj);
        }

        public override int GetHashCode()
        {
            int h = SevmRuntime.HashOf(Item1);
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item2));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item3));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item4));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item5));
            return h;
        }

        public override string ToString() => "(" + Text();
        private string Text() => SevmRuntime.TextOf(Item1) + ", " + SevmRuntime.TextOf(Item2) + ", " + SevmRuntime.TextOf(Item3) + ", " + SevmRuntime.TextOf(Item4) + ", " + SevmRuntime.TextOf(Item5) + ")";
        string ITupleRest.Text() => Text();
    }

    public struct ValueTuple<T1, T2, T3, T4, T5, T6> : IEquatable<ValueTuple<T1, T2, T3, T4, T5, T6>>, IComparable, IComparable<ValueTuple<T1, T2, T3, T4, T5, T6>>, ITupleRest
    {
        public T1 Item1;
        public T2 Item2;
        public T3 Item3;
        public T4 Item4;
        public T5 Item5;
        public T6 Item6;

        public ValueTuple(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5, T6 item6)
        {
            Item1 = item1;
            Item2 = item2;
            Item3 = item3;
            Item4 = item4;
            Item5 = item5;
            Item6 = item6;
        }

        public bool Equals(ValueTuple<T1, T2, T3, T4, T5, T6> other) => SevmRuntime.AreEqual(Item1, other.Item1) && SevmRuntime.AreEqual(Item2, other.Item2) && SevmRuntime.AreEqual(Item3, other.Item3) && SevmRuntime.AreEqual(Item4, other.Item4) && SevmRuntime.AreEqual(Item5, other.Item5) && SevmRuntime.AreEqual(Item6, other.Item6);
        public override bool Equals(object obj) => obj is ValueTuple<T1, T2, T3, T4, T5, T6> other && Equals(other);

        public int CompareTo(ValueTuple<T1, T2, T3, T4, T5, T6> other)
        {
            int c = SevmRuntime.Compare(Item1, other.Item1);
            if (c == 0)
                c = SevmRuntime.Compare(Item2, other.Item2);
            if (c == 0)
                c = SevmRuntime.Compare(Item3, other.Item3);
            if (c == 0)
                c = SevmRuntime.Compare(Item4, other.Item4);
            if (c == 0)
                c = SevmRuntime.Compare(Item5, other.Item5);
            return c != 0 ? c : SevmRuntime.Compare(Item6, other.Item6);
        }

        int IComparable.CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is ValueTuple<T1, T2, T3, T4, T5, T6>))
                throw new ArgumentException("The parameter must be a tuple of the same type.");
            return CompareTo((ValueTuple<T1, T2, T3, T4, T5, T6>)obj);
        }

        public override int GetHashCode()
        {
            int h = SevmRuntime.HashOf(Item1);
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item2));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item3));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item4));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item5));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item6));
            return h;
        }

        public override string ToString() => "(" + Text();
        private string Text() => SevmRuntime.TextOf(Item1) + ", " + SevmRuntime.TextOf(Item2) + ", " + SevmRuntime.TextOf(Item3) + ", " + SevmRuntime.TextOf(Item4) + ", " + SevmRuntime.TextOf(Item5) + ", " + SevmRuntime.TextOf(Item6) + ")";
        string ITupleRest.Text() => Text();
    }

    public struct ValueTuple<T1, T2, T3, T4, T5, T6, T7> : IEquatable<ValueTuple<T1, T2, T3, T4, T5, T6, T7>>, IComparable, IComparable<ValueTuple<T1, T2, T3, T4, T5, T6, T7>>, ITupleRest
    {
        public T1 Item1;
        public T2 Item2;
        public T3 Item3;
        public T4 Item4;
        public T5 Item5;
        public T6 Item6;
        public T7 Item7;

        public ValueTuple(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5, T6 item6, T7 item7)
        {
            Item1 = item1;
            Item2 = item2;
            Item3 = item3;
            Item4 = item4;
            Item5 = item5;
            Item6 = item6;
            Item7 = item7;
        }

        public bool Equals(ValueTuple<T1, T2, T3, T4, T5, T6, T7> other) => SevmRuntime.AreEqual(Item1, other.Item1) && SevmRuntime.AreEqual(Item2, other.Item2) && SevmRuntime.AreEqual(Item3, other.Item3) && SevmRuntime.AreEqual(Item4, other.Item4) && SevmRuntime.AreEqual(Item5, other.Item5) && SevmRuntime.AreEqual(Item6, other.Item6) && SevmRuntime.AreEqual(Item7, other.Item7);
        public override bool Equals(object obj) => obj is ValueTuple<T1, T2, T3, T4, T5, T6, T7> other && Equals(other);

        public int CompareTo(ValueTuple<T1, T2, T3, T4, T5, T6, T7> other)
        {
            int c = SevmRuntime.Compare(Item1, other.Item1);
            if (c == 0)
                c = SevmRuntime.Compare(Item2, other.Item2);
            if (c == 0)
                c = SevmRuntime.Compare(Item3, other.Item3);
            if (c == 0)
                c = SevmRuntime.Compare(Item4, other.Item4);
            if (c == 0)
                c = SevmRuntime.Compare(Item5, other.Item5);
            if (c == 0)
                c = SevmRuntime.Compare(Item6, other.Item6);
            return c != 0 ? c : SevmRuntime.Compare(Item7, other.Item7);
        }

        int IComparable.CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is ValueTuple<T1, T2, T3, T4, T5, T6, T7>))
                throw new ArgumentException("The parameter must be a tuple of the same type.");
            return CompareTo((ValueTuple<T1, T2, T3, T4, T5, T6, T7>)obj);
        }

        public override int GetHashCode()
        {
            int h = SevmRuntime.HashOf(Item1);
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item2));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item3));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item4));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item5));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item6));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item7));
            return h;
        }

        public override string ToString() => "(" + Text();
        private string Text() => SevmRuntime.TextOf(Item1) + ", " + SevmRuntime.TextOf(Item2) + ", " + SevmRuntime.TextOf(Item3) + ", " + SevmRuntime.TextOf(Item4) + ", " + SevmRuntime.TextOf(Item5) + ", " + SevmRuntime.TextOf(Item6) + ", " + SevmRuntime.TextOf(Item7) + ")";
        string ITupleRest.Text() => Text();
    }

    public struct ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest> : IEquatable<ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest>>, IComparable, IComparable<ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest>>, ITupleRest where TRest : struct
    {
        public T1 Item1;
        public T2 Item2;
        public T3 Item3;
        public T4 Item4;
        public T5 Item5;
        public T6 Item6;
        public T7 Item7;
        public TRest Rest;

        public ValueTuple(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5, T6 item6, T7 item7, TRest rest)
        {
            Item1 = item1;
            Item2 = item2;
            Item3 = item3;
            Item4 = item4;
            Item5 = item5;
            Item6 = item6;
            Item7 = item7;
            Rest = rest;
        }

        public bool Equals(ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest> other) => SevmRuntime.AreEqual(Item1, other.Item1) && SevmRuntime.AreEqual(Item2, other.Item2) && SevmRuntime.AreEqual(Item3, other.Item3) && SevmRuntime.AreEqual(Item4, other.Item4) && SevmRuntime.AreEqual(Item5, other.Item5) && SevmRuntime.AreEqual(Item6, other.Item6) && SevmRuntime.AreEqual(Item7, other.Item7) && SevmRuntime.AreEqual(Rest, other.Rest);
        public override bool Equals(object obj) => obj is ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest> other && Equals(other);

        public int CompareTo(ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest> other)
        {
            int c = SevmRuntime.Compare(Item1, other.Item1);
            if (c == 0)
                c = SevmRuntime.Compare(Item2, other.Item2);
            if (c == 0)
                c = SevmRuntime.Compare(Item3, other.Item3);
            if (c == 0)
                c = SevmRuntime.Compare(Item4, other.Item4);
            if (c == 0)
                c = SevmRuntime.Compare(Item5, other.Item5);
            if (c == 0)
                c = SevmRuntime.Compare(Item6, other.Item6);
            if (c == 0)
                c = SevmRuntime.Compare(Item7, other.Item7);
            return c != 0 ? c : SevmRuntime.Compare(Rest, other.Rest);
        }

        int IComparable.CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest>))
                throw new ArgumentException("The parameter must be a tuple of the same type.");
            return CompareTo((ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest>)obj);
        }

        public override int GetHashCode()
        {
            int h = SevmRuntime.HashOf(Item1);
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item2));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item3));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item4));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item5));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item6));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item7));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Rest));
            return h;
        }

        public override string ToString() => "(" + Text();
        private string Text() => SevmRuntime.TextOf(Item1) + ", " + SevmRuntime.TextOf(Item2) + ", " + SevmRuntime.TextOf(Item3) + ", " + SevmRuntime.TextOf(Item4) + ", " + SevmRuntime.TextOf(Item5) + ", " + SevmRuntime.TextOf(Item6) + ", " + SevmRuntime.TextOf(Item7) + ", " + ((object)Rest is ITupleRest r ? r.Text() : SevmRuntime.TextOf(Rest) + ")");
        string ITupleRest.Text() => Text();
    }

    public struct ValueTuple : IEquatable<ValueTuple>, IComparable, IComparable<ValueTuple>
    {
        public bool Equals(ValueTuple other) => true;
        public override bool Equals(object obj) => obj is ValueTuple;
        public int CompareTo(ValueTuple other) => 0;

        int IComparable.CompareTo(object obj)
        {
            if (obj != null && !(obj is ValueTuple))
                throw new ArgumentException("The parameter must be a tuple of the same type.");
            return obj == null ? 1 : 0;
        }

        public override int GetHashCode() => 0;
        public override string ToString() => "()";

        public static ValueTuple<T1> Create<T1>(T1 item1) =>
            new ValueTuple<T1>(item1);
        public static ValueTuple<T1, T2> Create<T1, T2>(T1 item1, T2 item2) =>
            new ValueTuple<T1, T2>(item1, item2);
        public static ValueTuple<T1, T2, T3> Create<T1, T2, T3>(T1 item1, T2 item2, T3 item3) =>
            new ValueTuple<T1, T2, T3>(item1, item2, item3);
        public static ValueTuple<T1, T2, T3, T4> Create<T1, T2, T3, T4>(T1 item1, T2 item2, T3 item3, T4 item4) =>
            new ValueTuple<T1, T2, T3, T4>(item1, item2, item3, item4);
        public static ValueTuple<T1, T2, T3, T4, T5> Create<T1, T2, T3, T4, T5>(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5) =>
            new ValueTuple<T1, T2, T3, T4, T5>(item1, item2, item3, item4, item5);
        public static ValueTuple<T1, T2, T3, T4, T5, T6> Create<T1, T2, T3, T4, T5, T6>(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5, T6 item6) =>
            new ValueTuple<T1, T2, T3, T4, T5, T6>(item1, item2, item3, item4, item5, item6);
        public static ValueTuple<T1, T2, T3, T4, T5, T6, T7> Create<T1, T2, T3, T4, T5, T6, T7>(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5, T6 item6, T7 item7) =>
            new ValueTuple<T1, T2, T3, T4, T5, T6, T7>(item1, item2, item3, item4, item5, item6, item7);
    }

    public class Tuple<T1> : IComparable, ITupleRest
    {
        public T1 Item1 { get; }

        public Tuple(T1 item1)
        {
            Item1 = item1;
        }

        public override bool Equals(object obj) => obj is Tuple<T1> other && SevmRuntime.AreEqual(Item1, other.Item1);

        private int CompareTo(Tuple<T1> other)
        {
            return SevmRuntime.Compare(Item1, other.Item1);
        }

        int IComparable.CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is Tuple<T1>))
                throw new ArgumentException("The parameter must be a tuple of the same type.");
            return CompareTo((Tuple<T1>)obj);
        }

        public override int GetHashCode()
        {
            int h = SevmRuntime.HashOf(Item1);
            return h;
        }

        public override string ToString() => "(" + ((ITupleRest)this).Text();
        string ITupleRest.Text() => SevmRuntime.TextOf(Item1) + ")";
    }

    public class Tuple<T1, T2> : IComparable, ITupleRest
    {
        public T1 Item1 { get; }
        public T2 Item2 { get; }

        public Tuple(T1 item1, T2 item2)
        {
            Item1 = item1;
            Item2 = item2;
        }

        public override bool Equals(object obj) => obj is Tuple<T1, T2> other && SevmRuntime.AreEqual(Item1, other.Item1) && SevmRuntime.AreEqual(Item2, other.Item2);

        private int CompareTo(Tuple<T1, T2> other)
        {
            int c = SevmRuntime.Compare(Item1, other.Item1);
            return c != 0 ? c : SevmRuntime.Compare(Item2, other.Item2);
        }

        int IComparable.CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is Tuple<T1, T2>))
                throw new ArgumentException("The parameter must be a tuple of the same type.");
            return CompareTo((Tuple<T1, T2>)obj);
        }

        public override int GetHashCode()
        {
            int h = SevmRuntime.HashOf(Item1);
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item2));
            return h;
        }

        public override string ToString() => "(" + ((ITupleRest)this).Text();
        string ITupleRest.Text() => SevmRuntime.TextOf(Item1) + ", " + SevmRuntime.TextOf(Item2) + ")";
    }

    public class Tuple<T1, T2, T3> : IComparable, ITupleRest
    {
        public T1 Item1 { get; }
        public T2 Item2 { get; }
        public T3 Item3 { get; }

        public Tuple(T1 item1, T2 item2, T3 item3)
        {
            Item1 = item1;
            Item2 = item2;
            Item3 = item3;
        }

        public override bool Equals(object obj) => obj is Tuple<T1, T2, T3> other && SevmRuntime.AreEqual(Item1, other.Item1) && SevmRuntime.AreEqual(Item2, other.Item2) && SevmRuntime.AreEqual(Item3, other.Item3);

        private int CompareTo(Tuple<T1, T2, T3> other)
        {
            int c = SevmRuntime.Compare(Item1, other.Item1);
            if (c == 0)
                c = SevmRuntime.Compare(Item2, other.Item2);
            return c != 0 ? c : SevmRuntime.Compare(Item3, other.Item3);
        }

        int IComparable.CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is Tuple<T1, T2, T3>))
                throw new ArgumentException("The parameter must be a tuple of the same type.");
            return CompareTo((Tuple<T1, T2, T3>)obj);
        }

        public override int GetHashCode()
        {
            int h = SevmRuntime.HashOf(Item1);
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item2));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item3));
            return h;
        }

        public override string ToString() => "(" + ((ITupleRest)this).Text();
        string ITupleRest.Text() => SevmRuntime.TextOf(Item1) + ", " + SevmRuntime.TextOf(Item2) + ", " + SevmRuntime.TextOf(Item3) + ")";
    }

    public class Tuple<T1, T2, T3, T4> : IComparable, ITupleRest
    {
        public T1 Item1 { get; }
        public T2 Item2 { get; }
        public T3 Item3 { get; }
        public T4 Item4 { get; }

        public Tuple(T1 item1, T2 item2, T3 item3, T4 item4)
        {
            Item1 = item1;
            Item2 = item2;
            Item3 = item3;
            Item4 = item4;
        }

        public override bool Equals(object obj) => obj is Tuple<T1, T2, T3, T4> other && SevmRuntime.AreEqual(Item1, other.Item1) && SevmRuntime.AreEqual(Item2, other.Item2) && SevmRuntime.AreEqual(Item3, other.Item3) && SevmRuntime.AreEqual(Item4, other.Item4);

        private int CompareTo(Tuple<T1, T2, T3, T4> other)
        {
            int c = SevmRuntime.Compare(Item1, other.Item1);
            if (c == 0)
                c = SevmRuntime.Compare(Item2, other.Item2);
            if (c == 0)
                c = SevmRuntime.Compare(Item3, other.Item3);
            return c != 0 ? c : SevmRuntime.Compare(Item4, other.Item4);
        }

        int IComparable.CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is Tuple<T1, T2, T3, T4>))
                throw new ArgumentException("The parameter must be a tuple of the same type.");
            return CompareTo((Tuple<T1, T2, T3, T4>)obj);
        }

        public override int GetHashCode()
        {
            int h = SevmRuntime.HashOf(Item1);
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item2));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item3));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item4));
            return h;
        }

        public override string ToString() => "(" + ((ITupleRest)this).Text();
        string ITupleRest.Text() => SevmRuntime.TextOf(Item1) + ", " + SevmRuntime.TextOf(Item2) + ", " + SevmRuntime.TextOf(Item3) + ", " + SevmRuntime.TextOf(Item4) + ")";
    }

    public class Tuple<T1, T2, T3, T4, T5> : IComparable, ITupleRest
    {
        public T1 Item1 { get; }
        public T2 Item2 { get; }
        public T3 Item3 { get; }
        public T4 Item4 { get; }
        public T5 Item5 { get; }

        public Tuple(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5)
        {
            Item1 = item1;
            Item2 = item2;
            Item3 = item3;
            Item4 = item4;
            Item5 = item5;
        }

        public override bool Equals(object obj) => obj is Tuple<T1, T2, T3, T4, T5> other && SevmRuntime.AreEqual(Item1, other.Item1) && SevmRuntime.AreEqual(Item2, other.Item2) && SevmRuntime.AreEqual(Item3, other.Item3) && SevmRuntime.AreEqual(Item4, other.Item4) && SevmRuntime.AreEqual(Item5, other.Item5);

        private int CompareTo(Tuple<T1, T2, T3, T4, T5> other)
        {
            int c = SevmRuntime.Compare(Item1, other.Item1);
            if (c == 0)
                c = SevmRuntime.Compare(Item2, other.Item2);
            if (c == 0)
                c = SevmRuntime.Compare(Item3, other.Item3);
            if (c == 0)
                c = SevmRuntime.Compare(Item4, other.Item4);
            return c != 0 ? c : SevmRuntime.Compare(Item5, other.Item5);
        }

        int IComparable.CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is Tuple<T1, T2, T3, T4, T5>))
                throw new ArgumentException("The parameter must be a tuple of the same type.");
            return CompareTo((Tuple<T1, T2, T3, T4, T5>)obj);
        }

        public override int GetHashCode()
        {
            int h = SevmRuntime.HashOf(Item1);
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item2));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item3));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item4));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item5));
            return h;
        }

        public override string ToString() => "(" + ((ITupleRest)this).Text();
        string ITupleRest.Text() => SevmRuntime.TextOf(Item1) + ", " + SevmRuntime.TextOf(Item2) + ", " + SevmRuntime.TextOf(Item3) + ", " + SevmRuntime.TextOf(Item4) + ", " + SevmRuntime.TextOf(Item5) + ")";
    }

    public class Tuple<T1, T2, T3, T4, T5, T6> : IComparable, ITupleRest
    {
        public T1 Item1 { get; }
        public T2 Item2 { get; }
        public T3 Item3 { get; }
        public T4 Item4 { get; }
        public T5 Item5 { get; }
        public T6 Item6 { get; }

        public Tuple(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5, T6 item6)
        {
            Item1 = item1;
            Item2 = item2;
            Item3 = item3;
            Item4 = item4;
            Item5 = item5;
            Item6 = item6;
        }

        public override bool Equals(object obj) => obj is Tuple<T1, T2, T3, T4, T5, T6> other && SevmRuntime.AreEqual(Item1, other.Item1) && SevmRuntime.AreEqual(Item2, other.Item2) && SevmRuntime.AreEqual(Item3, other.Item3) && SevmRuntime.AreEqual(Item4, other.Item4) && SevmRuntime.AreEqual(Item5, other.Item5) && SevmRuntime.AreEqual(Item6, other.Item6);

        private int CompareTo(Tuple<T1, T2, T3, T4, T5, T6> other)
        {
            int c = SevmRuntime.Compare(Item1, other.Item1);
            if (c == 0)
                c = SevmRuntime.Compare(Item2, other.Item2);
            if (c == 0)
                c = SevmRuntime.Compare(Item3, other.Item3);
            if (c == 0)
                c = SevmRuntime.Compare(Item4, other.Item4);
            if (c == 0)
                c = SevmRuntime.Compare(Item5, other.Item5);
            return c != 0 ? c : SevmRuntime.Compare(Item6, other.Item6);
        }

        int IComparable.CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is Tuple<T1, T2, T3, T4, T5, T6>))
                throw new ArgumentException("The parameter must be a tuple of the same type.");
            return CompareTo((Tuple<T1, T2, T3, T4, T5, T6>)obj);
        }

        public override int GetHashCode()
        {
            int h = SevmRuntime.HashOf(Item1);
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item2));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item3));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item4));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item5));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item6));
            return h;
        }

        public override string ToString() => "(" + ((ITupleRest)this).Text();
        string ITupleRest.Text() => SevmRuntime.TextOf(Item1) + ", " + SevmRuntime.TextOf(Item2) + ", " + SevmRuntime.TextOf(Item3) + ", " + SevmRuntime.TextOf(Item4) + ", " + SevmRuntime.TextOf(Item5) + ", " + SevmRuntime.TextOf(Item6) + ")";
    }

    public class Tuple<T1, T2, T3, T4, T5, T6, T7> : IComparable, ITupleRest
    {
        public T1 Item1 { get; }
        public T2 Item2 { get; }
        public T3 Item3 { get; }
        public T4 Item4 { get; }
        public T5 Item5 { get; }
        public T6 Item6 { get; }
        public T7 Item7 { get; }

        public Tuple(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5, T6 item6, T7 item7)
        {
            Item1 = item1;
            Item2 = item2;
            Item3 = item3;
            Item4 = item4;
            Item5 = item5;
            Item6 = item6;
            Item7 = item7;
        }

        public override bool Equals(object obj) => obj is Tuple<T1, T2, T3, T4, T5, T6, T7> other && SevmRuntime.AreEqual(Item1, other.Item1) && SevmRuntime.AreEqual(Item2, other.Item2) && SevmRuntime.AreEqual(Item3, other.Item3) && SevmRuntime.AreEqual(Item4, other.Item4) && SevmRuntime.AreEqual(Item5, other.Item5) && SevmRuntime.AreEqual(Item6, other.Item6) && SevmRuntime.AreEqual(Item7, other.Item7);

        private int CompareTo(Tuple<T1, T2, T3, T4, T5, T6, T7> other)
        {
            int c = SevmRuntime.Compare(Item1, other.Item1);
            if (c == 0)
                c = SevmRuntime.Compare(Item2, other.Item2);
            if (c == 0)
                c = SevmRuntime.Compare(Item3, other.Item3);
            if (c == 0)
                c = SevmRuntime.Compare(Item4, other.Item4);
            if (c == 0)
                c = SevmRuntime.Compare(Item5, other.Item5);
            if (c == 0)
                c = SevmRuntime.Compare(Item6, other.Item6);
            return c != 0 ? c : SevmRuntime.Compare(Item7, other.Item7);
        }

        int IComparable.CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is Tuple<T1, T2, T3, T4, T5, T6, T7>))
                throw new ArgumentException("The parameter must be a tuple of the same type.");
            return CompareTo((Tuple<T1, T2, T3, T4, T5, T6, T7>)obj);
        }

        public override int GetHashCode()
        {
            int h = SevmRuntime.HashOf(Item1);
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item2));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item3));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item4));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item5));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item6));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item7));
            return h;
        }

        public override string ToString() => "(" + ((ITupleRest)this).Text();
        string ITupleRest.Text() => SevmRuntime.TextOf(Item1) + ", " + SevmRuntime.TextOf(Item2) + ", " + SevmRuntime.TextOf(Item3) + ", " + SevmRuntime.TextOf(Item4) + ", " + SevmRuntime.TextOf(Item5) + ", " + SevmRuntime.TextOf(Item6) + ", " + SevmRuntime.TextOf(Item7) + ")";
    }

    public class Tuple<T1, T2, T3, T4, T5, T6, T7, TRest> : IComparable, ITupleRest
    {
        public T1 Item1 { get; }
        public T2 Item2 { get; }
        public T3 Item3 { get; }
        public T4 Item4 { get; }
        public T5 Item5 { get; }
        public T6 Item6 { get; }
        public T7 Item7 { get; }
        public TRest Rest { get; }

        public Tuple(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5, T6 item6, T7 item7, TRest rest)
        {
            Item1 = item1;
            Item2 = item2;
            Item3 = item3;
            Item4 = item4;
            Item5 = item5;
            Item6 = item6;
            Item7 = item7;
            Rest = rest;
        }

        public override bool Equals(object obj) => obj is Tuple<T1, T2, T3, T4, T5, T6, T7, TRest> other && SevmRuntime.AreEqual(Item1, other.Item1) && SevmRuntime.AreEqual(Item2, other.Item2) && SevmRuntime.AreEqual(Item3, other.Item3) && SevmRuntime.AreEqual(Item4, other.Item4) && SevmRuntime.AreEqual(Item5, other.Item5) && SevmRuntime.AreEqual(Item6, other.Item6) && SevmRuntime.AreEqual(Item7, other.Item7) && SevmRuntime.AreEqual(Rest, other.Rest);

        private int CompareTo(Tuple<T1, T2, T3, T4, T5, T6, T7, TRest> other)
        {
            int c = SevmRuntime.Compare(Item1, other.Item1);
            if (c == 0)
                c = SevmRuntime.Compare(Item2, other.Item2);
            if (c == 0)
                c = SevmRuntime.Compare(Item3, other.Item3);
            if (c == 0)
                c = SevmRuntime.Compare(Item4, other.Item4);
            if (c == 0)
                c = SevmRuntime.Compare(Item5, other.Item5);
            if (c == 0)
                c = SevmRuntime.Compare(Item6, other.Item6);
            if (c == 0)
                c = SevmRuntime.Compare(Item7, other.Item7);
            return c != 0 ? c : SevmRuntime.Compare(Rest, other.Rest);
        }

        int IComparable.CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is Tuple<T1, T2, T3, T4, T5, T6, T7, TRest>))
                throw new ArgumentException("The parameter must be a tuple of the same type.");
            return CompareTo((Tuple<T1, T2, T3, T4, T5, T6, T7, TRest>)obj);
        }

        public override int GetHashCode()
        {
            int h = SevmRuntime.HashOf(Item1);
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item2));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item3));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item4));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item5));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item6));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Item7));
            h = SevmRuntime.CombineHashes(h, SevmRuntime.HashOf(Rest));
            return h;
        }

        public override string ToString() => "(" + ((ITupleRest)this).Text();
        string ITupleRest.Text() => SevmRuntime.TextOf(Item1) + ", " + SevmRuntime.TextOf(Item2) + ", " + SevmRuntime.TextOf(Item3) + ", " + SevmRuntime.TextOf(Item4) + ", " + SevmRuntime.TextOf(Item5) + ", " + SevmRuntime.TextOf(Item6) + ", " + SevmRuntime.TextOf(Item7) + ", " + ((object)Rest is ITupleRest r ? r.Text() : SevmRuntime.TextOf(Rest) + ")");
    }

    public static class Tuple
    {
        public static Tuple<T1> Create<T1>(T1 item1) =>
            new Tuple<T1>(item1);
        public static Tuple<T1, T2> Create<T1, T2>(T1 item1, T2 item2) =>
            new Tuple<T1, T2>(item1, item2);
        public static Tuple<T1, T2, T3> Create<T1, T2, T3>(T1 item1, T2 item2, T3 item3) =>
            new Tuple<T1, T2, T3>(item1, item2, item3);
        public static Tuple<T1, T2, T3, T4> Create<T1, T2, T3, T4>(T1 item1, T2 item2, T3 item3, T4 item4) =>
            new Tuple<T1, T2, T3, T4>(item1, item2, item3, item4);
        public static Tuple<T1, T2, T3, T4, T5> Create<T1, T2, T3, T4, T5>(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5) =>
            new Tuple<T1, T2, T3, T4, T5>(item1, item2, item3, item4, item5);
        public static Tuple<T1, T2, T3, T4, T5, T6> Create<T1, T2, T3, T4, T5, T6>(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5, T6 item6) =>
            new Tuple<T1, T2, T3, T4, T5, T6>(item1, item2, item3, item4, item5, item6);
        public static Tuple<T1, T2, T3, T4, T5, T6, T7> Create<T1, T2, T3, T4, T5, T6, T7>(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5, T6 item6, T7 item7) =>
            new Tuple<T1, T2, T3, T4, T5, T6, T7>(item1, item2, item3, item4, item5, item6, item7);
    }
}
