using System.Collections;
using System.Collections.Generic;

namespace System.Linq
{
    public interface IGrouping<out TKey, out TElement> : IEnumerable<TElement>
    {
        TKey Key { get; }
    }

    public interface ILookup<TKey, TElement> : IEnumerable<IGrouping<TKey, TElement>>
    {
        int Count { get; }
        IEnumerable<TElement> this[TKey key] { get; }
        bool Contains(TKey key);
    }

    public interface IOrderedEnumerable<TElement> : IEnumerable<TElement> { }

    /// <summary>
    /// Queries over any IEnumerable, with the behaviour of .NET: most of them do nothing until something enumerates them.
    /// </summary>
    public static class Enumerable
    {
        private static void Check(object value, string name)
        {
            if (value == null)
                SevmRuntime.ArgumentNull(name);
        }

        private static InvalidOperationException NoElements() => new InvalidOperationException("Sequence contains no elements");
        private static InvalidOperationException NoMatch() => new InvalidOperationException("Sequence contains no matching element");
        private static InvalidOperationException MoreThanOne() => new InvalidOperationException("Sequence contains more than one element");
        private static InvalidOperationException MoreThanOneMatch() => new InvalidOperationException("Sequence contains more than one matching element");

        /* ---- Sources ----------------------------------------------------------- */

        public static IEnumerable<TResult> Empty<TResult>() => Array.Empty<TResult>();

        public static IEnumerable<int> Range(int start, int count)
        {
            if (count < 0 || (long)start + count - 1 > Int32.MaxValue)
                SevmRuntime.ArgumentOutOfRange("count");
            return RangeOf(start, count);
        }

        private static IEnumerable<int> RangeOf(int start, int count)
        {
            for (int i = 0; i < count; i++)
                yield return start + i;
        }

        public static IEnumerable<TResult> Repeat<TResult>(TResult element, int count)
        {
            if (count < 0)
                SevmRuntime.ArgumentOutOfRange("count");
            return RepeatOf(element, count);
        }

        private static IEnumerable<TResult> RepeatOf<TResult>(TResult element, int count)
        {
            for (int i = 0; i < count; i++)
                yield return element;
        }

        public static IEnumerable<TSource> AsEnumerable<TSource>(this IEnumerable<TSource> source) => source;

        public static IEnumerable<TSource> DefaultIfEmpty<TSource>(this IEnumerable<TSource> source) => DefaultIfEmpty(source, default(TSource));

        public static IEnumerable<TSource> DefaultIfEmpty<TSource>(this IEnumerable<TSource> source, TSource defaultValue)
        {
            Check(source, "source");
            return DefaultIterator(source, defaultValue);
        }

        private static IEnumerable<TSource> DefaultIterator<TSource>(IEnumerable<TSource> source, TSource defaultValue)
        {
            bool any = false;
            foreach (TSource s in source)
            {
                any = true;
                yield return s;
            }
            if (!any)
                yield return defaultValue;
        }

        public static IEnumerable<TResult> Cast<TResult>(this IEnumerable source)
        {
            if (source is IEnumerable<TResult> known)
                return known;
            Check(source, "source");
            return CastIterator<TResult>(source);
        }

        private static IEnumerable<TResult> CastIterator<TResult>(IEnumerable source)
        {
            foreach (object o in source)
                yield return (TResult)o;
        }

        public static IEnumerable<TResult> OfType<TResult>(this IEnumerable source)
        {
            Check(source, "source");
            return OfTypeIterator<TResult>(source);
        }

        private static IEnumerable<TResult> OfTypeIterator<TResult>(IEnumerable source)
        {
            foreach (object o in source)
                if (o is TResult)
                    yield return (TResult)o;
        }

        /* ---- Elements one by one ----------------------------------------------- */

        public static IEnumerable<TSource> Where<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            Check(source, "source");
            Check(predicate, "predicate");
            return WhereIterator<TSource>(source, predicate);
        }

        private static IEnumerable<TSource> WhereIterator<TSource>(IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            foreach (TSource s in source)
                if (predicate(s))
                    yield return s;
        }

        public static IEnumerable<TSource> Where<TSource>(this IEnumerable<TSource> source, Func<TSource, int, bool> predicate)
        {
            Check(source, "source");
            Check(predicate, "predicate");
            return WhereIterator<TSource>(source, predicate);
        }

        private static IEnumerable<TSource> WhereIterator<TSource>(IEnumerable<TSource> source, Func<TSource, int, bool> predicate)
        {
            int i = 0;
            foreach (TSource s in source)
                if (predicate(s, i++))
                    yield return s;
        }

        public static IEnumerable<TResult> Select<TSource, TResult>(this IEnumerable<TSource> source, Func<TSource, TResult> selector)
        {
            Check(source, "source");
            Check(selector, "selector");
            return SelectIterator<TSource, TResult>(source, selector);
        }

        private static IEnumerable<TResult> SelectIterator<TSource, TResult>(IEnumerable<TSource> source, Func<TSource, TResult> selector)
        {
            foreach (TSource s in source)
                yield return selector(s);
        }

        public static IEnumerable<TResult> Select<TSource, TResult>(this IEnumerable<TSource> source, Func<TSource, int, TResult> selector)
        {
            Check(source, "source");
            Check(selector, "selector");
            return SelectIterator<TSource, TResult>(source, selector);
        }

        private static IEnumerable<TResult> SelectIterator<TSource, TResult>(IEnumerable<TSource> source, Func<TSource, int, TResult> selector)
        {
            int i = 0;
            foreach (TSource s in source)
                yield return selector(s, i++);
        }

        public static IEnumerable<TResult> SelectMany<TSource, TResult>(this IEnumerable<TSource> source, Func<TSource, IEnumerable<TResult>> selector)
        {
            Check(source, "source");
            Check(selector, "selector");
            return SelectManyIterator<TSource, TResult>(source, selector);
        }

        private static IEnumerable<TResult> SelectManyIterator<TSource, TResult>(IEnumerable<TSource> source, Func<TSource, IEnumerable<TResult>> selector)
        {
            foreach (TSource s in source)
                foreach (TResult r in selector(s))
                    yield return r;
        }

        public static IEnumerable<TResult> SelectMany<TSource, TResult>(this IEnumerable<TSource> source, Func<TSource, int, IEnumerable<TResult>> selector)
        {
            Check(source, "source");
            Check(selector, "selector");
            return SelectManyIterator<TSource, TResult>(source, selector);
        }

        private static IEnumerable<TResult> SelectManyIterator<TSource, TResult>(IEnumerable<TSource> source, Func<TSource, int, IEnumerable<TResult>> selector)
        {
            int i = 0;
            foreach (TSource s in source)
                foreach (TResult r in selector(s, i++))
                    yield return r;
        }

        public static IEnumerable<TResult> SelectMany<TSource, TCollection, TResult>(this IEnumerable<TSource> source,
            Func<TSource, IEnumerable<TCollection>> collectionSelector, Func<TSource, TCollection, TResult> resultSelector)
        {
            Check(source, "source");
            Check(collectionSelector, "collectionSelector");
            Check(resultSelector, "resultSelector");
            return SelectManyIterator<TSource, TCollection, TResult>(source, collectionSelector, resultSelector);
        }

        private static IEnumerable<TResult> SelectManyIterator<TSource, TCollection, TResult>(IEnumerable<TSource> source,
            Func<TSource, IEnumerable<TCollection>> collectionSelector, Func<TSource, TCollection, TResult> resultSelector)
        {
            foreach (TSource s in source)
                foreach (TCollection c in collectionSelector(s))
                    yield return resultSelector(s, c);
        }

        public static IEnumerable<TResult> Zip<TFirst, TSecond, TResult>(this IEnumerable<TFirst> first, IEnumerable<TSecond> second, Func<TFirst, TSecond, TResult> resultSelector)
        {
            Check(first, "first");
            Check(second, "second");
            Check(resultSelector, "resultSelector");
            return ZipIterator<TFirst, TSecond, TResult>(first, second, resultSelector);
        }

        private static IEnumerable<TResult> ZipIterator<TFirst, TSecond, TResult>(IEnumerable<TFirst> first, IEnumerable<TSecond> second, Func<TFirst, TSecond, TResult> resultSelector)
        {
            using (IEnumerator<TFirst> a = first.GetEnumerator())
            using (IEnumerator<TSecond> b = second.GetEnumerator())
                while (a.MoveNext() && b.MoveNext())
                    yield return resultSelector(a.Current, b.Current);
        }

        /* ---- Parts and joins of sequences -------------------------------------- */

        public static IEnumerable<TSource> Take<TSource>(this IEnumerable<TSource> source, int count)
        {
            Check(source, "source");
            return TakeIterator<TSource>(source, count);
        }

        private static IEnumerable<TSource> TakeIterator<TSource>(IEnumerable<TSource> source, int count)
        {
            if (count > 0)
                foreach (TSource s in source)
                {
                    yield return s;
                    if (--count == 0)
                        break;
                }
        }

        public static IEnumerable<TSource> Skip<TSource>(this IEnumerable<TSource> source, int count)
        {
            Check(source, "source");
            return SkipIterator<TSource>(source, count);
        }

        private static IEnumerable<TSource> SkipIterator<TSource>(IEnumerable<TSource> source, int count)
        {
            foreach (TSource s in source)
                if (count > 0)
                    count--;
                else
                    yield return s;
        }

        public static IEnumerable<TSource> TakeWhile<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            Check(source, "source");
            Check(predicate, "predicate");
            return TakeWhileIterator<TSource>(source, predicate);
        }

        private static IEnumerable<TSource> TakeWhileIterator<TSource>(IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            foreach (TSource s in source)
            {
                if (!predicate(s))
                    break;
                yield return s;
            }
        }

        public static IEnumerable<TSource> TakeWhile<TSource>(this IEnumerable<TSource> source, Func<TSource, int, bool> predicate)
        {
            Check(source, "source");
            Check(predicate, "predicate");
            return TakeWhileIterator<TSource>(source, predicate);
        }

        private static IEnumerable<TSource> TakeWhileIterator<TSource>(IEnumerable<TSource> source, Func<TSource, int, bool> predicate)
        {
            int i = 0;
            foreach (TSource s in source)
            {
                if (!predicate(s, i++))
                    break;
                yield return s;
            }
        }

        public static IEnumerable<TSource> SkipWhile<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            Check(source, "source");
            Check(predicate, "predicate");
            return SkipWhileIterator<TSource>(source, predicate);
        }

        private static IEnumerable<TSource> SkipWhileIterator<TSource>(IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            bool found = false;
            foreach (TSource s in source)
                if (found || !predicate(s))
                {
                    found = true;
                    yield return s;
                }
        }

        public static IEnumerable<TSource> SkipWhile<TSource>(this IEnumerable<TSource> source, Func<TSource, int, bool> predicate)
        {
            Check(source, "source");
            Check(predicate, "predicate");
            return SkipWhileIterator<TSource>(source, predicate);
        }

        private static IEnumerable<TSource> SkipWhileIterator<TSource>(IEnumerable<TSource> source, Func<TSource, int, bool> predicate)
        {
            int i = 0;
            bool found = false;
            foreach (TSource s in source)
                if (found || !predicate(s, i++))
                {
                    found = true;
                    yield return s;
                }
        }

        public static IEnumerable<TSource> Concat<TSource>(this IEnumerable<TSource> first, IEnumerable<TSource> second)
        {
            Check(first, "first");
            Check(second, "second");
            return ConcatIterator<TSource>(first, second);
        }

        private static IEnumerable<TSource> ConcatIterator<TSource>(IEnumerable<TSource> first, IEnumerable<TSource> second)
        {
            foreach (TSource s in first)
                yield return s;
            foreach (TSource s in second)
                yield return s;
        }

        public static IEnumerable<TSource> Append<TSource>(this IEnumerable<TSource> source, TSource element)
        {
            Check(source, "source");
            return AppendIterator<TSource>(source, element);
        }

        private static IEnumerable<TSource> AppendIterator<TSource>(IEnumerable<TSource> source, TSource element)
        {
            foreach (TSource s in source)
                yield return s;
            yield return element;
        }

        public static IEnumerable<TSource> Prepend<TSource>(this IEnumerable<TSource> source, TSource element)
        {
            Check(source, "source");
            return PrependIterator<TSource>(source, element);
        }

        private static IEnumerable<TSource> PrependIterator<TSource>(IEnumerable<TSource> source, TSource element)
        {
            yield return element;
            foreach (TSource s in source)
                yield return s;
        }

        public static IEnumerable<TSource> Reverse<TSource>(this IEnumerable<TSource> source)
        {
            Check(source, "source");
            return ReverseIterator<TSource>(source);
        }

        private static IEnumerable<TSource> ReverseIterator<TSource>(IEnumerable<TSource> source)
        {
            TSource[] items = ToArray(source);
            for (int i = items.Length - 1; i >= 0; i--)
                yield return items[i];
        }

        public static IEnumerable<TSource> Reverse<TSource>(this TSource[] source) => Reverse((IEnumerable<TSource>)source);

        /* ---- Sets -------------------------------------------------------------- */

        public static IEnumerable<TSource> Distinct<TSource>(this IEnumerable<TSource> source) => Distinct(source, null);

        public static IEnumerable<TSource> Distinct<TSource>(this IEnumerable<TSource> source, IEqualityComparer<TSource> comparer)
        {
            Check(source, "source");
            return DistinctIterator<TSource>(source, comparer);
        }

        private static IEnumerable<TSource> DistinctIterator<TSource>(IEnumerable<TSource> source, IEqualityComparer<TSource> comparer)
        {
            var seen = new HashSet<TSource>(comparer);
            foreach (TSource s in source)
                if (seen.Add(s))
                    yield return s;
        }

        public static IEnumerable<TSource> Union<TSource>(this IEnumerable<TSource> first, IEnumerable<TSource> second) => Union(first, second, null);

        public static IEnumerable<TSource> Union<TSource>(this IEnumerable<TSource> first, IEnumerable<TSource> second, IEqualityComparer<TSource> comparer) =>
            Distinct(Concat(first, second), comparer);

        public static IEnumerable<TSource> Intersect<TSource>(this IEnumerable<TSource> first, IEnumerable<TSource> second) => Intersect(first, second, null);

        public static IEnumerable<TSource> Intersect<TSource>(this IEnumerable<TSource> first, IEnumerable<TSource> second, IEqualityComparer<TSource> comparer)
        {
            Check(first, "first");
            Check(second, "second");
            return IntersectIterator<TSource>(first, second, comparer);
        }

        private static IEnumerable<TSource> IntersectIterator<TSource>(IEnumerable<TSource> first, IEnumerable<TSource> second, IEqualityComparer<TSource> comparer)
        {
            var wanted = new HashSet<TSource>(second, comparer);
            foreach (TSource s in first)
                if (wanted.Remove(s))
                    yield return s;
        }

        public static IEnumerable<TSource> Except<TSource>(this IEnumerable<TSource> first, IEnumerable<TSource> second) => Except(first, second, null);

        public static IEnumerable<TSource> Except<TSource>(this IEnumerable<TSource> first, IEnumerable<TSource> second, IEqualityComparer<TSource> comparer)
        {
            Check(first, "first");
            Check(second, "second");
            return ExceptIterator<TSource>(first, second, comparer);
        }

        private static IEnumerable<TSource> ExceptIterator<TSource>(IEnumerable<TSource> first, IEnumerable<TSource> second, IEqualityComparer<TSource> comparer)
        {
            var seen = new HashSet<TSource>(second, comparer);
            foreach (TSource s in first)
                if (seen.Add(s))
                    yield return s;
        }

        /* ---- Order ------------------------------------------------------------- */

        public static IOrderedEnumerable<TSource> OrderBy<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
            OrderBy(source, keySelector, null);

        public static IOrderedEnumerable<TSource> OrderBy<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey> comparer)
        {
            Check(source, "source");
            Check(keySelector, "keySelector");
            return new Ordered<TSource, TKey>(source, null, keySelector, comparer, false);
        }

        public static IOrderedEnumerable<TSource> OrderByDescending<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
            OrderByDescending(source, keySelector, null);

        public static IOrderedEnumerable<TSource> OrderByDescending<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey> comparer)
        {
            Check(source, "source");
            Check(keySelector, "keySelector");
            return new Ordered<TSource, TKey>(source, null, keySelector, comparer, true);
        }

        public static IOrderedEnumerable<TSource> ThenBy<TSource, TKey>(this IOrderedEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
            ThenBy(source, keySelector, null);

        public static IOrderedEnumerable<TSource> ThenBy<TSource, TKey>(this IOrderedEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey> comparer)
        {
            Check(source, "source");
            Check(keySelector, "keySelector");
            return new Ordered<TSource, TKey>(((Ordered<TSource>)source).Source, (Ordered<TSource>)source, keySelector, comparer, false);
        }

        public static IOrderedEnumerable<TSource> ThenByDescending<TSource, TKey>(this IOrderedEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
            ThenByDescending(source, keySelector, null);

        public static IOrderedEnumerable<TSource> ThenByDescending<TSource, TKey>(this IOrderedEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey> comparer)
        {
            Check(source, "source");
            Check(keySelector, "keySelector");
            return new Ordered<TSource, TKey>(((Ordered<TSource>)source).Source, (Ordered<TSource>)source, keySelector, comparer, true);
        }

        private abstract class Ordered<TSource> : IOrderedEnumerable<TSource>
        {
            internal readonly IEnumerable<TSource> Source;
            private readonly Ordered<TSource> before; /* counts more than this one */

            protected Ordered(IEnumerable<TSource> source, Ordered<TSource> before)
            {
                Source = source;
                this.before = before;
            }

            protected abstract void Prepare(TSource[] items);
            protected abstract int CompareKeys(int a, int b);

            private void PrepareAll(TSource[] items)
            {
                if (before != null)
                    before.PrepareAll(items);
                Prepare(items);
            }

            private int CompareAll(int a, int b)
            {
                int order = before == null ? 0 : before.CompareAll(a, b);
                return order != 0 ? order : CompareKeys(a, b);
            }

            public IEnumerator<TSource> GetEnumerator()
            {
                TSource[] items = ToArray(Source);
                PrepareAll(items);
                var map = new int[items.Length];
                for (int i = 0; i < map.Length; i++)
                    map[i] = i;
                /* Equal elements stay in their order. */
                Array.Sort(map, (a, b) => { int order = CompareAll(a, b); return order != 0 ? order : a - b; });
                foreach (int i in map)
                    yield return items[i];
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        private sealed class Ordered<TSource, TKey> : Ordered<TSource>
        {
            private readonly Func<TSource, TKey> selector;
            private readonly IComparer<TKey> comparer;
            private readonly bool descending;
            private TKey[] keys;

            internal Ordered(IEnumerable<TSource> source, Ordered<TSource> before, Func<TSource, TKey> selector, IComparer<TKey> comparer, bool descending)
                : base(source, before)
            {
                this.selector = selector;
                this.comparer = comparer;
                this.descending = descending;
            }

            protected override void Prepare(TSource[] items)
            {
                keys = new TKey[items.Length];
                for (int i = 0; i < keys.Length; i++)
                    keys[i] = selector(items[i]);
            }

            protected override int CompareKeys(int a, int b)
            {
                int order = comparer == null ? SevmRuntime.Compare(keys[a], keys[b]) : comparer.Compare(keys[a], keys[b]);
                return !descending ? order : order < 0 ? 1 : order > 0 ? -1 : 0;
            }
        }

        /* ---- Groups ------------------------------------------------------------ */

        private sealed class Grouping<TKey, TElement> : List<TElement>, IGrouping<TKey, TElement>
        {
            internal Grouping(TKey key) { Key = key; }
            public TKey Key { get; }
        }

        /* The groups are in the order of their first elements, and null can be a key. */
        private static Lookup<TKey, TElement> Group<TSource, TKey, TElement>(IEnumerable<TSource> source, Func<TSource, TKey> keySelector,
            Func<TSource, TElement> elementSelector, IEqualityComparer<TKey> comparer, bool withNull)
        {
            var result = new Lookup<TKey, TElement>(comparer);
            foreach (TSource s in source)
            {
                TKey key = keySelector(s);
                if (withNull || key != null)
                    result.Add(key, elementSelector(s));
            }
            return result;
        }

        private static T Same<T>(T value) => value;

        /// <summary>What ToLookup returns.</summary>
        public sealed class Lookup<TKey, TElement> : ILookup<TKey, TElement>
        {
            private readonly Dictionary<ValueTuple<TKey>, int> places;
            private readonly List<IGrouping<TKey, TElement>> groups = new List<IGrouping<TKey, TElement>>();

            private sealed class KeyComparer : IEqualityComparer<ValueTuple<TKey>>
            {
                private readonly IEqualityComparer<TKey> comparer;
                internal KeyComparer(IEqualityComparer<TKey> comparer) { this.comparer = comparer; }
                public bool Equals(ValueTuple<TKey> a, ValueTuple<TKey> b) => comparer.Equals(a.Item1, b.Item1);
                public int GetHashCode(ValueTuple<TKey> k) => k.Item1 == null ? 0 : comparer.GetHashCode(k.Item1);
            }

            internal Lookup(IEqualityComparer<TKey> comparer)
            {
                places = new Dictionary<ValueTuple<TKey>, int>(comparer == null ? null : new KeyComparer(comparer));
            }

            internal void Add(TKey key, TElement element)
            {
                if (!places.TryGetValue(new ValueTuple<TKey>(key), out int i))
                {
                    places[new ValueTuple<TKey>(key)] = i = groups.Count;
                    groups.Add(new Grouping<TKey, TElement>(key));
                }
                ((Grouping<TKey, TElement>)groups[i]).Add(element);
            }

            public int Count => groups.Count;
            public bool Contains(TKey key) => places.ContainsKey(new ValueTuple<TKey>(key));
            public IEnumerable<TElement> this[TKey key] => places.TryGetValue(new ValueTuple<TKey>(key), out int i) ? groups[i] : Enumerable.Empty<TElement>();
            public IEnumerator<IGrouping<TKey, TElement>> GetEnumerator() => ((IEnumerable<IGrouping<TKey, TElement>>)groups).GetEnumerator();
            IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<IGrouping<TKey, TElement>>)groups).GetEnumerator();
        }

        public static ILookup<TKey, TSource> ToLookup<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
            ToLookup(source, keySelector, Same, null);

        public static ILookup<TKey, TSource> ToLookup<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector, IEqualityComparer<TKey> comparer) =>
            ToLookup(source, keySelector, Same, comparer);

        public static ILookup<TKey, TElement> ToLookup<TSource, TKey, TElement>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector,
            Func<TSource, TElement> elementSelector) => ToLookup(source, keySelector, elementSelector, null);

        public static ILookup<TKey, TElement> ToLookup<TSource, TKey, TElement>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector,
            Func<TSource, TElement> elementSelector, IEqualityComparer<TKey> comparer)
        {
            Check(source, "source");
            Check(keySelector, "keySelector");
            Check(elementSelector, "elementSelector");
            return Group(source, keySelector, elementSelector, comparer, true);
        }

        public static IEnumerable<IGrouping<TKey, TSource>> GroupBy<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
            GroupBy(source, keySelector, Same, (IEqualityComparer<TKey>)null);

        public static IEnumerable<IGrouping<TKey, TSource>> GroupBy<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector,
            IEqualityComparer<TKey> comparer) => GroupBy(source, keySelector, Same, comparer);

        public static IEnumerable<IGrouping<TKey, TElement>> GroupBy<TSource, TKey, TElement>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector,
            Func<TSource, TElement> elementSelector) => GroupBy(source, keySelector, elementSelector, (IEqualityComparer<TKey>)null);

        public static IEnumerable<IGrouping<TKey, TElement>> GroupBy<TSource, TKey, TElement>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector,
            Func<TSource, TElement> elementSelector, IEqualityComparer<TKey> comparer)
        {
            Check(source, "source");
            Check(keySelector, "keySelector");
            Check(elementSelector, "elementSelector");
            return GroupIterator<TSource, TKey, TElement>(source, keySelector, elementSelector, comparer);
        }

        private static IEnumerable<IGrouping<TKey, TElement>> GroupIterator<TSource, TKey, TElement>(IEnumerable<TSource> source, Func<TSource, TKey> keySelector,
            Func<TSource, TElement> elementSelector, IEqualityComparer<TKey> comparer)
        {
            foreach (IGrouping<TKey, TElement> g in Group(source, keySelector, elementSelector, comparer, true))
                yield return g;
        }

        public static IEnumerable<TResult> GroupBy<TSource, TKey, TResult>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector,
            Func<TKey, IEnumerable<TSource>, TResult> resultSelector) => GroupBy(source, keySelector, Same, resultSelector, null);

        public static IEnumerable<TResult> GroupBy<TSource, TKey, TResult>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector,
            Func<TKey, IEnumerable<TSource>, TResult> resultSelector, IEqualityComparer<TKey> comparer) => GroupBy(source, keySelector, Same, resultSelector, comparer);

        public static IEnumerable<TResult> GroupBy<TSource, TKey, TElement, TResult>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector,
            Func<TSource, TElement> elementSelector, Func<TKey, IEnumerable<TElement>, TResult> resultSelector) =>
            GroupBy(source, keySelector, elementSelector, resultSelector, null);

        public static IEnumerable<TResult> GroupBy<TSource, TKey, TElement, TResult>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector,
            Func<TSource, TElement> elementSelector, Func<TKey, IEnumerable<TElement>, TResult> resultSelector, IEqualityComparer<TKey> comparer)
        {
            Check(resultSelector, "resultSelector");
            return Select(GroupBy(source, keySelector, elementSelector, comparer), g => resultSelector(g.Key, g));
        }

        public static IEnumerable<TResult> Join<TOuter, TInner, TKey, TResult>(this IEnumerable<TOuter> outer, IEnumerable<TInner> inner,
            Func<TOuter, TKey> outerKeySelector, Func<TInner, TKey> innerKeySelector, Func<TOuter, TInner, TResult> resultSelector) =>
            Join(outer, inner, outerKeySelector, innerKeySelector, resultSelector, null);

        public static IEnumerable<TResult> Join<TOuter, TInner, TKey, TResult>(this IEnumerable<TOuter> outer, IEnumerable<TInner> inner,
            Func<TOuter, TKey> outerKeySelector, Func<TInner, TKey> innerKeySelector, Func<TOuter, TInner, TResult> resultSelector, IEqualityComparer<TKey> comparer)
        {
            Check(outer, "outer");
            Check(inner, "inner");
            Check(outerKeySelector, "outerKeySelector");
            Check(innerKeySelector, "innerKeySelector");
            Check(resultSelector, "resultSelector");
            return JoinIterator<TOuter, TInner, TKey, TResult>(outer, inner, outerKeySelector, innerKeySelector, resultSelector, comparer);
        }

        private static IEnumerable<TResult> JoinIterator<TOuter, TInner, TKey, TResult>(IEnumerable<TOuter> outer, IEnumerable<TInner> inner,
            Func<TOuter, TKey> outerKeySelector, Func<TInner, TKey> innerKeySelector, Func<TOuter, TInner, TResult> resultSelector, IEqualityComparer<TKey> comparer)
        {
            Lookup<TKey, TInner> groups = Group(inner, innerKeySelector, Same, comparer, false);
            foreach (TOuter o in outer)
            {
                TKey key = outerKeySelector(o);
                if (key != null)
                    foreach (TInner i in groups[key])
                        yield return resultSelector(o, i);
            }
        }

        public static IEnumerable<TResult> GroupJoin<TOuter, TInner, TKey, TResult>(this IEnumerable<TOuter> outer, IEnumerable<TInner> inner,
            Func<TOuter, TKey> outerKeySelector, Func<TInner, TKey> innerKeySelector, Func<TOuter, IEnumerable<TInner>, TResult> resultSelector) =>
            GroupJoin(outer, inner, outerKeySelector, innerKeySelector, resultSelector, null);

        public static IEnumerable<TResult> GroupJoin<TOuter, TInner, TKey, TResult>(this IEnumerable<TOuter> outer, IEnumerable<TInner> inner,
            Func<TOuter, TKey> outerKeySelector, Func<TInner, TKey> innerKeySelector, Func<TOuter, IEnumerable<TInner>, TResult> resultSelector, IEqualityComparer<TKey> comparer)
        {
            Check(outer, "outer");
            Check(inner, "inner");
            Check(outerKeySelector, "outerKeySelector");
            Check(innerKeySelector, "innerKeySelector");
            Check(resultSelector, "resultSelector");
            return GroupJoinIterator<TOuter, TInner, TKey, TResult>(outer, inner, outerKeySelector, innerKeySelector, resultSelector, comparer);
        }

        private static IEnumerable<TResult> GroupJoinIterator<TOuter, TInner, TKey, TResult>(IEnumerable<TOuter> outer, IEnumerable<TInner> inner,
            Func<TOuter, TKey> outerKeySelector, Func<TInner, TKey> innerKeySelector, Func<TOuter, IEnumerable<TInner>, TResult> resultSelector, IEqualityComparer<TKey> comparer)
        {
            Lookup<TKey, TInner> groups = Group(inner, innerKeySelector, Same, comparer, false);
            foreach (TOuter o in outer)
            {
                TKey key = outerKeySelector(o);
                yield return resultSelector(o, key == null ? Empty<TInner>() : groups[key]);
            }
        }

        /* ---- Collections ------------------------------------------------------- */

        public static List<TSource> ToList<TSource>(this IEnumerable<TSource> source)
        {
            Check(source, "source");
            return new List<TSource>(source);
        }

        public static TSource[] ToArray<TSource>(this IEnumerable<TSource> source) => ToList(source).ToArray();

        public static HashSet<TSource> ToHashSet<TSource>(this IEnumerable<TSource> source) => ToHashSet(source, null);

        public static HashSet<TSource> ToHashSet<TSource>(this IEnumerable<TSource> source, IEqualityComparer<TSource> comparer)
        {
            Check(source, "source");
            return new HashSet<TSource>(source, comparer);
        }

        public static Dictionary<TKey, TSource> ToDictionary<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
            ToDictionary(source, keySelector, Same, null);

        public static Dictionary<TKey, TSource> ToDictionary<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector,
            IEqualityComparer<TKey> comparer) => ToDictionary(source, keySelector, Same, comparer);

        public static Dictionary<TKey, TElement> ToDictionary<TSource, TKey, TElement>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector,
            Func<TSource, TElement> elementSelector) => ToDictionary(source, keySelector, elementSelector, null);

        public static Dictionary<TKey, TElement> ToDictionary<TSource, TKey, TElement>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector,
            Func<TSource, TElement> elementSelector, IEqualityComparer<TKey> comparer)
        {
            Check(source, "source");
            Check(keySelector, "keySelector");
            Check(elementSelector, "elementSelector");
            var result = new Dictionary<TKey, TElement>(comparer);
            foreach (TSource s in source)
                result.Add(keySelector(s), elementSelector(s));
            return result;
        }

        /* ---- One element ------------------------------------------------------- */

        /* The first, last or only element that fits. `found` counts them, up to 2 for the only one. */
        private static TSource Pick<TSource>(IEnumerable<TSource> source, Func<TSource, bool> predicate, bool first, out int found)
        {
            Check(source, "source");
            TSource result = default(TSource);
            found = 0;
            foreach (TSource s in source)
            {
                if (predicate != null && !predicate(s))
                    continue;
                result = s;
                if (found < 2)
                    found++;
                if (first)
                    break;
            }
            return result;
        }

        public static TSource First<TSource>(this IEnumerable<TSource> source)
        {
            TSource result = Pick(source, null, true, out int found);
            if (found == 0)
                throw NoElements();
            return result;
        }

        public static TSource First<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            Check(predicate, "predicate");
            TSource result = Pick(source, predicate, true, out int found);
            if (found == 0)
                throw NoMatch();
            return result;
        }

        public static TSource FirstOrDefault<TSource>(this IEnumerable<TSource> source)
        {
            TSource result = Pick(source, null, true, out int found);
            return result;
        }

        public static TSource FirstOrDefault<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            Check(predicate, "predicate");
            TSource result = Pick(source, predicate, true, out int found);
            return result;
        }

        public static TSource Last<TSource>(this IEnumerable<TSource> source)
        {
            TSource result = Pick(source, null, false, out int found);
            if (found == 0)
                throw NoElements();
            return result;
        }

        public static TSource Last<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            Check(predicate, "predicate");
            TSource result = Pick(source, predicate, false, out int found);
            if (found == 0)
                throw NoMatch();
            return result;
        }

        public static TSource LastOrDefault<TSource>(this IEnumerable<TSource> source)
        {
            TSource result = Pick(source, null, false, out int found);
            return result;
        }

        public static TSource LastOrDefault<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            Check(predicate, "predicate");
            TSource result = Pick(source, predicate, false, out int found);
            return result;
        }

        public static TSource Single<TSource>(this IEnumerable<TSource> source)
        {
            TSource result = Pick(source, null, false, out int found);
            if (found == 0)
                throw NoElements();
            if (found > 1)
                throw MoreThanOne();
            return result;
        }

        public static TSource Single<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            Check(predicate, "predicate");
            TSource result = Pick(source, predicate, false, out int found);
            if (found == 0)
                throw NoMatch();
            if (found > 1)
                throw MoreThanOneMatch();
            return result;
        }

        public static TSource SingleOrDefault<TSource>(this IEnumerable<TSource> source)
        {
            TSource result = Pick(source, null, false, out int found);
            if (found > 1)
                throw MoreThanOne();
            return result;
        }

        public static TSource SingleOrDefault<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            Check(predicate, "predicate");
            TSource result = Pick(source, predicate, false, out int found);
            if (found > 1)
                throw MoreThanOneMatch();
            return result;
        }

        private static bool TryElementAt<TSource>(IEnumerable<TSource> source, int index, out TSource result)
        {
            Check(source, "source");
            result = default(TSource);
            if (index < 0)
                return false;
            if (source is IList<TSource> list)
            {
                if (index >= list.Count)
                    return false;
                result = list[index];
                return true;
            }
            foreach (TSource s in source)
                if (index-- == 0)
                {
                    result = s;
                    return true;
                }
            return false;
        }

        public static TSource ElementAt<TSource>(this IEnumerable<TSource> source, int index)
        {
            if (!TryElementAt(source, index, out TSource result))
                SevmRuntime.ArgumentOutOfRange("index");
            return result;
        }

        public static TSource ElementAtOrDefault<TSource>(this IEnumerable<TSource> source, int index)
        {
            TryElementAt(source, index, out TSource result);
            return result;
        }

        /* ---- Questions --------------------------------------------------------- */

        public static bool Any<TSource>(this IEnumerable<TSource> source)
        {
            Check(source, "source");
            using (IEnumerator<TSource> e = source.GetEnumerator())
                return e.MoveNext();
        }

        public static bool Any<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            Check(source, "source");
            Check(predicate, "predicate");
            foreach (TSource s in source)
                if (predicate(s))
                    return true;
            return false;
        }

        public static bool All<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            Check(source, "source");
            Check(predicate, "predicate");
            foreach (TSource s in source)
                if (!predicate(s))
                    return false;
            return true;
        }

        public static bool Contains<TSource>(this IEnumerable<TSource> source, TSource value)
        {
            Check(source, "source");
            return source is ICollection<TSource> known ? known.Contains(value) : Contains(source, value, null);
        }

        public static bool Contains<TSource>(this IEnumerable<TSource> source, TSource value, IEqualityComparer<TSource> comparer)
        {
            Check(source, "source");
            foreach (TSource s in source)
                if (comparer == null ? SevmRuntime.AreEqual(s, value) : comparer.Equals(s, value))
                    return true;
            return false;
        }

        public static bool SequenceEqual<TSource>(this IEnumerable<TSource> first, IEnumerable<TSource> second) => SequenceEqual(first, second, null);

        public static bool SequenceEqual<TSource>(this IEnumerable<TSource> first, IEnumerable<TSource> second, IEqualityComparer<TSource> comparer)
        {
            Check(first, "first");
            Check(second, "second");
            using (IEnumerator<TSource> a = first.GetEnumerator())
            using (IEnumerator<TSource> b = second.GetEnumerator())
            {
                while (a.MoveNext())
                    if (!b.MoveNext() || !(comparer == null ? SevmRuntime.AreEqual(a.Current, b.Current) : comparer.Equals(a.Current, b.Current)))
                        return false;
                return !b.MoveNext();
            }
        }

        public static int Count<TSource>(this IEnumerable<TSource> source)
        {
            Check(source, "source");
            if (source is ICollection<TSource> known)
                return known.Count;
            int count = 0;
            foreach (TSource s in source)
                count++;
            return count;
        }

        public static int Count<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate) => (int)LongCount(source, predicate);
        public static long LongCount<TSource>(this IEnumerable<TSource> source) => Count(source);

        public static long LongCount<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            Check(source, "source");
            Check(predicate, "predicate");
            long count = 0;
            foreach (TSource s in source)
                if (predicate(s))
                    count++;
            return count;
        }

        public static TSource Aggregate<TSource>(this IEnumerable<TSource> source, Func<TSource, TSource, TSource> func)
        {
            Check(source, "source");
            Check(func, "func");
            using (IEnumerator<TSource> e = source.GetEnumerator())
            {
                if (!e.MoveNext())
                    throw NoElements();
                TSource result = e.Current;
                while (e.MoveNext())
                    result = func(result, e.Current);
                return result;
            }
        }

        public static TAccumulate Aggregate<TSource, TAccumulate>(this IEnumerable<TSource> source, TAccumulate seed, Func<TAccumulate, TSource, TAccumulate> func)
        {
            Check(source, "source");
            Check(func, "func");
            TAccumulate result = seed;
            foreach (TSource s in source)
                result = func(result, s);
            return result;
        }

        public static TResult Aggregate<TSource, TAccumulate, TResult>(this IEnumerable<TSource> source, TAccumulate seed,
            Func<TAccumulate, TSource, TAccumulate> func, Func<TAccumulate, TResult> resultSelector)
        {
            Check(resultSelector, "resultSelector");
            return resultSelector(Aggregate(source, seed, func));
        }

        /* ---- Smallest and largest ---------------------------------------------- */

        /* sign: 1 for the largest, -1 for the smallest. Null does not count. */
        private static TSource Extreme<TSource>(IEnumerable<TSource> source, int sign)
        {
            Check(source, "source");
            TSource result = default(TSource);
            bool any = false;
            foreach (TSource s in source)
                if (s != null && (!any || SevmRuntime.Compare(s, result) * (long)sign > 0))
                {
                    result = s;
                    any = true;
                }
            if (!any && default(TSource) != null)
                throw NoElements();
            return result;
        }

        public static TSource Max<TSource>(this IEnumerable<TSource> source) => Extreme(source, 1);
        public static TSource Min<TSource>(this IEnumerable<TSource> source) => Extreme(source, -1);
        public static TResult Max<TSource, TResult>(this IEnumerable<TSource> source, Func<TSource, TResult> selector) => Extreme(Select(source, selector), 1);
        public static TResult Min<TSource, TResult>(this IEnumerable<TSource> source, Func<TSource, TResult> selector) => Extreme(Select(source, selector), -1);

        /* ---- Sums -------------------------------------------------------------- */

        public static int Sum(this IEnumerable<int> source)
        {
            Check(source, "source");
            long sum = 0;
            foreach (int s in source)
                sum = Add(sum, s, Int32.MinValue, Int32.MaxValue);
            return (int)sum;
        }

        public static int? Sum(this IEnumerable<int?> source) => Sum(Values(source));
        public static int Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, int> selector) => Sum(Select(source, selector));
        public static int? Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, int?> selector) => Sum(Select(source, selector));

        public static double Average(this IEnumerable<int> source) => Average(Nullables(source)) ?? throw NoElements();

        public static double? Average(this IEnumerable<int?> source)
        {
            Check(source, "source");
            long sum = 0;
            long count = 0;
            foreach (int? s in source)
                if (s.HasValue)
                {
                    sum = Add(sum, s.GetValueOrDefault(), Int64.MinValue, Int64.MaxValue);
                    count++;
                }
            return count == 0 ? (double?)null : (double)((double)sum / count);
        }

        public static double Average<TSource>(this IEnumerable<TSource> source, Func<TSource, int> selector) => Average(Select(source, selector));
        public static double? Average<TSource>(this IEnumerable<TSource> source, Func<TSource, int?> selector) => Average(Select(source, selector));

        public static long Sum(this IEnumerable<long> source)
        {
            Check(source, "source");
            long sum = 0;
            foreach (long s in source)
                sum = Add(sum, s, Int64.MinValue, Int64.MaxValue);
            return sum;
        }

        public static long? Sum(this IEnumerable<long?> source) => Sum(Values(source));
        public static long Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, long> selector) => Sum(Select(source, selector));
        public static long? Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, long?> selector) => Sum(Select(source, selector));

        public static double Average(this IEnumerable<long> source) => Average(Nullables(source)) ?? throw NoElements();

        public static double? Average(this IEnumerable<long?> source)
        {
            Check(source, "source");
            long sum = 0;
            long count = 0;
            foreach (long? s in source)
                if (s.HasValue)
                {
                    sum = Add(sum, s.GetValueOrDefault(), Int64.MinValue, Int64.MaxValue);
                    count++;
                }
            return count == 0 ? (double?)null : (double)((double)sum / count);
        }

        public static double Average<TSource>(this IEnumerable<TSource> source, Func<TSource, long> selector) => Average(Select(source, selector));
        public static double? Average<TSource>(this IEnumerable<TSource> source, Func<TSource, long?> selector) => Average(Select(source, selector));

        public static float Sum(this IEnumerable<float> source)
        {
            Check(source, "source");
            double sum = 0;
            foreach (float s in source)
                sum += s;
            return (float)sum;
        }

        public static float? Sum(this IEnumerable<float?> source) => Sum(Values(source));
        public static float Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, float> selector) => Sum(Select(source, selector));
        public static float? Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, float?> selector) => Sum(Select(source, selector));

        public static float Average(this IEnumerable<float> source) => Average(Nullables(source)) ?? throw NoElements();

        public static float? Average(this IEnumerable<float?> source)
        {
            Check(source, "source");
            double sum = 0;
            long count = 0;
            foreach (float? s in source)
                if (s.HasValue)
                {
                    sum += s.GetValueOrDefault();
                    count++;
                }
            return count == 0 ? (float?)null : (float)(sum / count);
        }

        public static float Average<TSource>(this IEnumerable<TSource> source, Func<TSource, float> selector) => Average(Select(source, selector));
        public static float? Average<TSource>(this IEnumerable<TSource> source, Func<TSource, float?> selector) => Average(Select(source, selector));

        public static double Sum(this IEnumerable<double> source)
        {
            Check(source, "source");
            double sum = 0;
            foreach (double s in source)
                sum += s;
            return sum;
        }

        public static double? Sum(this IEnumerable<double?> source) => Sum(Values(source));
        public static double Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, double> selector) => Sum(Select(source, selector));
        public static double? Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, double?> selector) => Sum(Select(source, selector));

        public static double Average(this IEnumerable<double> source) => Average(Nullables(source)) ?? throw NoElements();

        public static double? Average(this IEnumerable<double?> source)
        {
            Check(source, "source");
            double sum = 0;
            long count = 0;
            foreach (double? s in source)
                if (s.HasValue)
                {
                    sum += s.GetValueOrDefault();
                    count++;
                }
            return count == 0 ? (double?)null : (double)(sum / count);
        }

        public static double Average<TSource>(this IEnumerable<TSource> source, Func<TSource, double> selector) => Average(Select(source, selector));
        public static double? Average<TSource>(this IEnumerable<TSource> source, Func<TSource, double?> selector) => Average(Select(source, selector));

        private static long Add(long a, long b, long minimum, long maximum)
        {
            if (b > 0 ? a > maximum - b : a < minimum - b)
                throw new OverflowException("Arithmetic operation resulted in an overflow.");
            return a + b;
        }

        private static IEnumerable<T> Values<T>(IEnumerable<T?> source) where T : struct
        {
            Check(source, "source");
            return Select(Where(source, s => s.HasValue), s => s.GetValueOrDefault());
        }

        private static IEnumerable<T?> Nullables<T>(IEnumerable<T> source) where T : struct => Select(source, s => (T?)s);
    }
}
