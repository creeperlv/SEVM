using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;

/* Collections, arrays as collections, and iterators. */
namespace CollectionTests
{
    public class Item : IComparable<Item>
    {
        public int Key;
        public string Name;
        public Item(int key, string name) { Key = key; Name = name; }
        public int CompareTo(Item other) => Key.CompareTo(other.Key);
        public override string ToString() => Key + Name;
    }

    public struct Point
    {
        public int X, Y;
        public Point(int x, int y) { X = x; Y = y; }
        public override string ToString() => X + "/" + Y;
    }

    public class Backwards : IComparer<int> { public int Compare(int a, int b) => b.CompareTo(a); }
    public class Remainder : IEqualityComparer<int>
    {
        public bool Equals(int a, int b) => a % 10 == b % 10;
        public int GetHashCode(int a) => a % 10;
    }

    public class Loud : Collection<string>
    {
        protected override void InsertItem(int index, string item) => base.InsertItem(index, item + "!");
        protected override void RemoveItem(int index) { Show.Line("removes", this[index]); base.RemoveItem(index); }
    }

    public class Keyed : KeyedCollection<int, Item> { protected override int GetKeyForItem(Item item) => item.Key; }

    public class Tree : IEnumerable<int>
    {
        public int Value;
        public Tree Left, Right;

        public IEnumerator<int> GetEnumerator()
        {
            if (Left != null)
                foreach (int i in Left)
                    yield return i;
            yield return Value;
            if (Right != null)
                foreach (int i in Right)
                    yield return i;
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public static class Collections
    {
        private static string Text<T>(IEnumerable<T> items) => "[" + string.Join(",", items) + "]";

        private static string Fails(Action action)
        {
            try
            {
                action();
                return "no";
            }
            catch (InvalidOperationException) { return "InvalidOperation"; }
            catch (ArgumentOutOfRangeException) { return "OutOfRange"; }
            catch (ArgumentNullException) { return "Null"; }
            catch (ArgumentException) { return "Argument"; }
            catch (KeyNotFoundException) { return "NotFound"; }
            catch (NotSupportedException) { return "NotSupported"; }
            catch (IndexOutOfRangeException) { return "Index"; }
            catch (InvalidCastException) { return "Cast"; }
        }

        private static void Lists()
        {
            var list = new List<int> { 5, 3, 8 };
            for (int i = 0; i < 10; i++)
                list.Add(i * i % 7);
            Show.Line("list", Text(list) + list.Count);
            list.Insert(1, 100);
            list.RemoveAt(0);
            list.InsertRange(2, new[] { 7, 7, 7 });
            list.AddRange(list);
            Show.Line("list", Text(list));
            Show.Line("remove", list.Remove(7) + " " + list.Remove(99) + " " + list.RemoveAll(x => x == 7) + " " + Text(list));
            Show.Line("find", list.IndexOf(8) + " " + list.LastIndexOf(8) + " " + list.Contains(100) + " " + list.Find(x => x > 50) + " " + list.FindIndex(x => x == 4) + " " + list.FindLast(x => x < 3) + " " + list.Exists(x => x < 0) + " " + list.TrueForAll(x => x >= 0));
            list.Sort();
            Show.Line("sort", Text(list) + list.BinarySearch(5) + " " + list.BinarySearch(6));
            list.Sort(new Backwards());
            Show.Line("sort", Text(list));
            list.Sort((a, b) => a % 3 - b % 3);
            Show.Line("sort", Text(list));
            list.Reverse();
            list.RemoveRange(3, 5);
            Show.Line("range", Text(list) + Text(list.GetRange(2, 4)) + Text(list.FindAll(x => x % 2 == 0)) + Text(list.ConvertAll(x => "n" + x)));
            Show.Line("fails", Fails(() => { foreach (int i in list) list.Add(i); }) + Fails(() => list[100].ToString()) + Fails(() => list.RemoveAt(-1)) + Fails(() => list.GetRange(5, 100)) + Fails(() => list.AddRange(null)));
            int sum = 0;
            list.ForEach(x => sum += x);
            Show.Line("sum", sum);
            var points = new List<Point> { new Point(1, 2), new Point(3, 4) };
            Point p = points[0];
            p.X = 9;
            points[0] = p;
            Show.Line("structs", Text(points) + points.IndexOf(new Point(3, 4)) + points.Contains(new Point(1, 2)));
            IList<int> i1 = list;
            i1[0] = 77;
            ICollection<int> i2 = list;
            IReadOnlyList<int> i3 = list;
            IList i4 = list;
            i4.Add(5);
            Show.Line("interfaces", i1[0] + " " + i2.Count + " " + i3[1] + " " + i4[0] + " " + i4.Contains("x") + " " + i4.IndexOf(77) + " " + i4.IsReadOnly + Fails(() => i4.Add("x")) + Fails(() => i4.Add(null)));
            var texts = new List<string> { "one", null, "three" };
            texts.Sort();
            Show.Line("texts", Text(texts) + texts.IndexOf(null) + texts.Contains("three"));
            foreach (object o in (IEnumerable)texts)
                Show.Line("object", o == null ? "null" : o.ToString());
            Show.Line("capacity", new List<int>(10).Capacity + " " + new List<int>().Capacity + " " + new List<string>(texts).Count);
            Show.Line("name", list.ToString() + texts);
            Show.Line("readonly", Text(list.AsReadOnly()) + Fails(() => ((IList<int>)list.AsReadOnly()).Add(1)));
        }

        private static void Dictionaries()
        {
            var d = new Dictionary<string, int> { ["one"] = 1, ["two"] = 2 };
            d.Add("three", 3);
            d["two"] = 22;
            foreach (KeyValuePair<string, int> p in d)
                Show.Line("pair", p.Key + p.Value + p);
            Show.Line("get", d["one"] + " " + d.TryGetValue("two", out int v) + v + " " + d.TryGetValue("no", out v) + v + " " + d.ContainsKey("three") + d.ContainsKey("four") + d.ContainsValue(3) + d.ContainsValue(4));
            Show.Line("fails", Fails(() => d["x"]++) + Fails(() => d.Add("one", 1)) + Fails(() => d.Add(null, 1)) + Fails(() => { foreach (string s in d.Keys) d.Add(s + s, 0); }));
            d.Remove("one");
            d.Remove("three");
            d["a"] = 1;
            d["b"] = 2;
            d["c"] = 3;
            Show.Line("order", Text(d) + Text(d.Keys) + Text(d.Values) + d.Count);
            var many = new Dictionary<int, long>();
            for (int i = 0; i < 1000; i++)
                many[i * 7919 % 10007] = i;
            long sum = 0;
            for (int i = 0; i < 10007; i += 3)
                if (many.TryGetValue(i, out long found))
                {
                    sum += found;
                    many.Remove(i);
                }
            Show.Line("many", many.Count + " " + sum);
            var structs = new Dictionary<Point, string> { [new Point(1, 2)] = "a", [new Point(2, 1)] = "b" };
            Show.Line("structs", structs[new Point(2, 1)] + structs.ContainsKey(new Point(3, 3)));
            var enums = new Dictionary<DayOfWeek_, int> { [DayOfWeek_.Tue] = 2 };
            Show.Line("enums", enums[DayOfWeek_.Tue] + Text(enums));
            var rest = new Dictionary<int, string>(new Remainder()) { [3] = "three" };
            Show.Line("comparer", rest[13] + rest.ContainsKey(4));
            var ignore = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["Abc"] = 1 };
            ignore["ABC"]++;
            Show.Line("ignore", Text(ignore));
            IDictionary<string, int> i1 = d;
            i1.Add(new KeyValuePair<string, int>("k", 9));
            IDictionary i2 = d;
            Show.Line("interfaces", i1.Contains(new KeyValuePair<string, int>("k", 9)) + " " + i1.Contains(new KeyValuePair<string, int>("k", 8)) + " " + i2["k"] + " " + (i2[5] == null) + " " + i1.Keys.Count);
            foreach (DictionaryEntry e in i2)
                Show.Line("entry", e.Key + "=" + e.Value);
            d.Clear();
            Show.Line("clear", d.Count + Text(d));
            var lists = new Dictionary<string, List<int>>();
            foreach (string s in new[] { "a", "b", "a" })
            {
                if (!lists.TryGetValue(s, out List<int> l))
                    lists[s] = l = new List<int>();
                l.Add(l.Count);
            }
            Show.Line("lists", lists["a"].Count + lists["b"].Count);
            var (key, value) = new KeyValuePair<int, string>(1, "x");
            Show.Line("parts", key + value);
        }

        private enum DayOfWeek_ { Mon, Tue }

        private static void Sets()
        {
            var a = new HashSet<int> { 1, 2, 3, 4 };
            Show.Line("add", a.Add(3) + " " + a.Add(5) + Text(a));
            var b = new HashSet<int>(new[] { 4, 5, 6, 6 });
            var c = new HashSet<int>(a);
            c.IntersectWith(b);
            Show.Line("intersect", Text(c));
            c = new HashSet<int>(a);
            c.ExceptWith(b);
            Show.Line("except", Text(c));
            c.UnionWith(b);
            Show.Line("union", Text(c));
            c.SymmetricExceptWith(new[] { 1, 9 });
            Show.Line("symmetric", Text(c));
            Show.Line("tests", a.IsSubsetOf(c) + " " + a.IsSupersetOf(new[] { 1, 2 }) + " " + a.Overlaps(b) + " " + a.SetEquals(new List<int> { 5, 4, 3, 2, 1, 1 }) + " " + a.IsProperSubsetOf(a) + " " + a.IsProperSupersetOf(new int[0]));
            Show.Line("where", a.RemoveWhere(x => x % 2 == 0) + Text(a));
            var s = new SortedSet<string> { "pear", "apple", "fig", "apple" };
            Show.Line("sorted", Text(s) + s.Min + s.Max + s.Count + Text(s.Reverse()) + s.Contains("fig"));
            var n = new SortedSet<int>(new Backwards());
            for (int i = 0; i < 200; i++)
                n.Add(i * 37 % 101);
            for (int i = 0; i < 101; i += 2)
                n.Remove(i);
            Show.Line("sorted", n.Count + Text(n));
            n.IntersectWith(new[] { 1, 3, 5, 6 });
            Show.Line("sorted", Text(n));
        }

        private static void Sorted_()
        {
            var d = new SortedDictionary<string, int> { ["m"] = 1, ["b"] = 2, ["z"] = 3 };
            d["b"] = 5;
            Show.Line("dictionary", Text(d) + Text(d.Keys) + Text(d.Values) + d.Remove("m") + d.ContainsKey("m") + d.Count + Fails(() => d["q"].ToString()) + Fails(() => d.Add("b", 1)));
            var l = new SortedList<int, string> { { 5, "five" }, { 1, "one" }, { 3, "three" } };
            l[2] = "two";
            Show.Line("list", Text(l) + Text(l.Keys) + l.IndexOfKey(3) + l.IndexOfValue("one") + l.Values[2] + l.Remove(1) + l.Count);
        }

        private static void Sequences()
        {
            var s = new Stack<int>();
            for (int i = 0; i < 6; i++)
                s.Push(i);
            Show.Line("stack", s.Pop() + s.Peek() + Text(s) + s.Count + s.Contains(3) + Text(s.ToArray()) + Fails(() => new Stack<int>().Pop()));
            Show.Line("stack", Text(new Stack<string>(new[] { "a", "b" })));
            var q = new Queue<string>();
            for (int i = 0; i < 20; i++)
            {
                q.Enqueue("q" + i);
                if (i % 3 != 0)
                    q.Dequeue();
            }
            Show.Line("queue", Text(q) + q.Peek() + q.Count + q.Contains("q19") + Text(q.ToArray()) + Fails(() => new Queue<int>().Dequeue()));
            var l = new LinkedList<int>(new[] { 1, 2, 3 });
            LinkedListNode<int> two = l.Find(2);
            l.AddBefore(two, 10);
            l.AddAfter(two, 20);
            l.AddFirst(0);
            l.AddLast(9);
            l.Remove(3);
            l.RemoveFirst();
            Show.Line("linked", Text(l) + l.Count + two.Previous.Value + two.Next.Value + (l.First.Previous == null) + (l.Last.Next == null) + l.Last.Value + Fails(() => l.Remove(new LinkedListNode<int>(1))));
        }

        private static void Models()
        {
            var c = new Loud { "a", "b" };
            c.Insert(0, "c");
            c.Remove("a!");
            c[0] = "z";
            Show.Line("collection", Text(c) + c.Count + c.IndexOf("b!"));
            var k = new Keyed { new Item(5, "five"), new Item(3, "three") };
            Show.Line("keyed", k[3].Name + k.Contains(5) + k.Contains(4) + Text(k) + Fails(() => k.Add(new Item(5, "x"))));
            var r = new ReadOnlyDictionary<string, int>(new Dictionary<string, int> { ["x"] = 1 });
            Show.Line("readonly", r["x"] + Text(r) + Fails(() => ((IDictionary<string, int>)r).Add("y", 1)));
        }

        private static void Untyped()
        {
            var a = new ArrayList { 1, "two", null, 3.5, new Item(1, "x") };
            a.Remove("two");
            a.Insert(0, 'c');
            Show.Line("arraylist", a.Count + " " + a[0] + a[1] + a.IndexOf(1) + a.Contains(3.5) + a.Contains("two"));
            var n = new ArrayList { 3, 1, 2 };
            n.Sort();
            Show.Line("arraylist", (int)n[0] * 100 + (int)n[1] * 10 + (int)n[2]);
            Show.Line("fails", Fails(() => new ArrayList { 1, "x" }.Sort()));
            var h = new Hashtable { ["k"] = 1, [5] = "five" };
            h[5] = "FIVE";
            Show.Line("hashtable", h["k"] + " " + h[5] + (h["none"] == null) + h.Count + h.ContainsKey(5));
            var s = new Stack();
            s.Push(1);
            s.Push("x");
            var q = new Queue();
            q.Enqueue(1);
            q.Enqueue("x");
            Show.Line("others", s.Pop().ToString() + q.Dequeue());
            var b = new BitArray(40);
            b[3] = b[35] = true;
            b.Not();
            int set = 0;
            foreach (bool x in b)
                set += x ? 1 : 0;
            Show.Line("bits", set + " " + b[3] + b[4]);
        }

        private static void Arrays()
        {
            int[] a = { 5, 2, 9, 1 };
            IEnumerable<int> e = a;
            IList<int> l = a;
            IReadOnlyList<int> r = a;
            ICollection<int> c = a;
            IList o = a;
            Show.Line("array", Text(e) + l[2] + r.Count + c.Contains(9) + l.IndexOf(1) + o[0] + o.Count + c.IsReadOnly + Fails(() => c.Add(1)));
            l[0] = 50;
            o[1] = 20;
            Show.Line("array", a[0] + a[1] + Fails(() => l[9].ToString()));
            int sum = 0;
            foreach (int i in e)
                sum += i;
            foreach (object i in (IEnumerable)a)
                sum += (int)i;
            Show.Line("sum", sum);
            IEnumerable<object> texts = new[] { "a", "b" };
            foreach (object t in texts)
                Show.Line("variant", t is string s ? s : "wrong");
            IEnumerable<object> list = new List<string> { "x" };
            Show.Line("variant", Text(list));
            object any = a;
            Show.Line("tests", (any is IEnumerable<int>) + " " + (any is IList) + " " + (any is IEnumerable<long>) + " " + (any is IEnumerable<string>) + " " + (new string[0] is IEnumerable<object>));
            Array.Sort(a);
            Show.Line("sort", Text(a) + Array.IndexOf(a, 9) + Array.BinarySearch(a, 20));
            Array.Reverse(a);
            Array.Resize(ref a, 6);
            Show.Line("resize", Text(a) + Text(Array.ConvertAll(a, x => x / 2.0 > 1)) + Array.Find(a, x => x < 10) + Array.FindIndex(a, x => x == 0) + Array.Exists(a, x => x == 7));
            var copy = new int[8];
            Array.Copy(a, 1, copy, 2, 3);
            Array.Copy(copy, 2, copy, 3, 3);
            a.CopyTo(copy, 0);
            Array.Clear(copy, 0, 2);
            Show.Line("copy", Text(copy) + Text((int[])copy.Clone()) + Fails(() => Array.Copy(a, copy, 7)) + Fails(() => a.CopyTo(copy, 5)));
            string[] keys = { "c", "a", "b" };
            int[] values = { 3, 1, 2 };
            Array.Sort(keys, values);
            Show.Line("keys", Text(keys) + Text(values));
            Show.Line("empty", Array.Empty<int>().Length + Text(Array.FindAll(keys, k => k != "b")) + new int[3].Rank + a.GetLength(0) + a.GetUpperBound(0));
            IEnumerable<char> chars = "abc";
            Show.Line("chars", Text(chars) + string.Concat(chars) + string.Join("-", new List<string> { "p", "q" }) + string.Join("-", 1, "x", null) + new string("xyz".ToCharArray()));
        }

        /* The order of equal elements must be that of .NET, too. */
        private static void Sorting()
        {
            uint seed = 12345;
            foreach (int n in new[] { 2, 3, 5, 16, 17, 40, 100, 1000 })
            {
                var items = new Item[n];
                for (int i = 0; i < n; i++)
                {
                    seed = seed * 1664525 + 1013904223;
                    items[i] = new Item((int)(seed >> 16) % (n / 3 + 1), "#" + i);
                }
                var list = new List<Item>(items);
                list.Sort((x, y) => x.Key - y.Key);
                Show.Line("sorted", n <= 100 ? Text(list) : list[0].ToString() + list[500] + list[999]);
                var numbers = new long[n];
                for (int i = 0; i < n; i++)
                    numbers[i] = items[i].Key * 1000003L % 997;
                Array.Sort(numbers);
                bool ordered = true;
                for (int i = 1; i < n; i++)
                    ordered &= numbers[i - 1] <= numbers[i];
                Show.Line("ordered", ordered);
            }
            /* Many steps with a bad pivot lead to the heap. */
            var bad = new List<int>();
            for (int i = 0; i < 300; i++)
                bad.Add(i < 150 ? i * 2 : (i - 150) * 2 + 1);
            bad.Sort((x, y) => x.CompareTo(y));
            Show.Line("bad", bad[0] + " " + bad[150] + " " + bad[299]);
            Show.Line("fails", Fails(() => new List<object> { 1, "a" }.Sort()) + Fails(() => new List<object> { new object(), new object() }.Sort()));
        }

        /* ---- Iterators ------------------------------------------------------------ */

        private static IEnumerable<int> Count(int from, int to)
        {
            Show.Line("starts", from);
            for (int i = from; i < to; i++)
                yield return i;
            Show.Line("ends", to);
        }

        private static IEnumerable<string> Guarded(int fail)
        {
            try
            {
                yield return "first";
                try
                {
                    yield return "second";
                    if (fail == 1)
                        throw new InvalidOperationException("inside");
                    if (fail == 2)
                        yield break;
                }
                finally
                {
                    Show.Line("finally", "inner");
                }
                yield return "third";
            }
            finally
            {
                Show.Line("finally", "outer");
            }
            yield return "last";
        }

        private static IEnumerable<T> Repeat<T>(T value, int times) { while (times-- > 0) yield return value; }

        private static IEnumerator<long> Squares()
        {
            for (long i = 1; ; i++)
                yield return i * i;
        }

        private static void Iterators()
        {
            IEnumerable<int> lazy = Count(1, 4);
            Show.Line("lazy", "nothing yet");
            Show.Line("count", Text(lazy));
            foreach (int i in lazy)
                if (i == 2)
                    break;
            Show.Line("guarded", Text(Guarded(0)));
            Show.Line("guarded", Text(Guarded(2)));
            foreach (string s in Guarded(0))
            {
                Show.Line("item", s);
                if (s == "second")
                    break;
            }
            Show.Line("fails", Fails(() => { foreach (string s in Guarded(1)) Show.Line("item", s); }));
            Show.Line("fails", Fails(() => { foreach (string s in Guarded(0)) if (s == "third") throw new ArgumentException(); }));
            IEnumerator<long> squares = Squares();
            long sum = 0;
            for (int i = 0; i < 10 && squares.MoveNext(); i++)
                sum += squares.Current;
            Show.Line("squares", sum);
            Show.Line("reset", Fails(() => squares.Reset()));
            Show.Line("repeat", Text(Repeat("ab", 3)) + Text(Repeat(new Point(1, 1), 2)));
            var tree = new Tree { Value = 5, Left = new Tree { Value = 2, Right = new Tree { Value = 3 } }, Right = new Tree { Value = 9 } };
            Show.Line("tree", Text(tree));
        }

        public static void Run()
        {
            Lists();
            Dictionaries();
            Sets();
            Sorted_();
            Sequences();
            Models();
            Untyped();
            Arrays();
            Sorting();
            Iterators();
        }
    }
}
