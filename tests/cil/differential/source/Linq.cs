using System;
using System.Collections.Generic;
using System.Linq;

/* LINQ, with both kinds of syntax. */
namespace LinqTests
{
    public class Person
    {
        public string Name, City;
        public int Age;
        public Person(string name, int age, string city) { Name = name; Age = age; City = city; }
        public override string ToString() => Name;
    }

    public static class Queries
    {
        private static readonly Person[] people =
        {
            new Person("Ann", 31, "Oslo"), new Person("Bob", 25, "Rome"), new Person("Cid", 31, "Rome"), new Person("Dee", 19, null), new Person("Eve", 25, "Oslo"),
            new Person("Fay", 40, "Lima")
        };

        private static string Text<T>(IEnumerable<T> items) => "[" + string.Join(",", items) + "]";

        private static string Fails(Action action)
        {
            try
            {
                action();
                return "no";
            }
            catch (InvalidOperationException e) { return e.Message; }
            catch (ArgumentException e) { return e.ParamName; }
            catch (InvalidCastException) { return "Cast"; }
            catch (OverflowException) { return "Overflow"; }
        }

        private static IEnumerable<int> Loud(int n)
        {
            for (int i = 0; i < n; i++)
            {
                Show.Line("makes", i);
                yield return i;
            }
        }

        private static void Elements()
        {
            int[] n = { 5, 3, 8, 1, 9, 2 };
            Show.Line("where", Text(n.Where(x => x > 2).Select(x => x * 10)) + Text(n.Where((x, i) => i % 2 == 0)) + Text(n.Select((x, i) => x * i)));
            Show.Line("many", Text(new[] { 1, 2, 3 }.SelectMany(x => Enumerable.Repeat(x, x))) + Text(people.SelectMany(p => p.Name, (p, c) => c + p.Age)) + Text(n.SelectMany((x, i) => new[] { x, i })));
            Show.Line("parts", Text(n.Take(2)) + Text(n.Skip(4)) + Text(n.TakeWhile(x => x != 1)) + Text(n.SkipWhile(x => x != 1)) + Text(n.Skip(1).Take(3).Reverse()) + Text(n.TakeWhile((x, i) => i < 1)) + Text(n.SkipWhile((x, i) => i < 5)));
            Show.Line("joined", Text(n.Concat(new[] { 7 }).Append(6).Prepend(0)) + Text(n.Zip(people, (a, p) => a + p.Name)));
            Show.Line("sets", Text(new[] { 1, 2, 1, 3, 2 }.Distinct()) + Text(n.Union(new[] { 3, 4 })) + Text(n.Intersect(new[] { 9, 5, 5 })) + Text(n.Except(new[] { 5, 9 })) + Text(new[] { "a", "A", "b" }.Distinct(StringComparer.OrdinalIgnoreCase)));
            Show.Line("sources", Text(Enumerable.Range(3, 4)) + Text(Enumerable.Empty<string>()) + Text(new int[0].DefaultIfEmpty()) + Text(new int[0].DefaultIfEmpty(4)) + Text(n.DefaultIfEmpty(4)));
            object[] mixed = { 1, "two", 3, null, "four" };
            Show.Line("types", Text(mixed.OfType<string>()) + Text(mixed.OfType<int>()) + Text(new object[] { 1, 2 }.Cast<int>()) + Fails(() => mixed.Cast<int>().ToList()));
            Show.Line("lazy", 0);
            IEnumerable<int> lazy = Loud(10).Where(x => x % 2 == 1).Select(x => x * x);
            Show.Line("lazy", 1);
            Show.Line("lazy", lazy.First());
            Show.Line("lazy", Text(lazy.Take(2)));
        }

        private static void Order()
        {
            Show.Line("order", Text(people.OrderBy(p => p.Age)) + Text(people.OrderByDescending(p => p.Age)) + Text(people.OrderBy(p => p.City).ThenByDescending(p => p.Name)));
            Show.Line("order", Text(people.OrderBy(p => p.Age).ThenBy(p => p.City).ThenBy(p => p.Name)) + Text(people.OrderBy(p => p.City, StringComparer.Ordinal).Select(p => p.City ?? "-")));
            Show.Line("order", Text(Enumerable.Range(0, 50).OrderBy(x => x * 7 % 5).ThenBy(x => -x)));
            var query = from p in people where p.Age > 20 orderby p.Age descending, p.Name select p.Name + p.Age;
            Show.Line("query", Text(query));
            var pairs = from a in new[] { 1, 2, 3 } from b in new[] { 10, 20 } let c = a * b where c != 40 select new { a, c };
            foreach (var x in pairs)
                Show.Line("pair", x.a + " " + x.c + x);
        }

        private static void Groups()
        {
            foreach (IGrouping<string, Person> g in people.GroupBy(p => p.City))
                Show.Line("group", (g.Key ?? "none") + Text(g) + g.Count());
            Show.Line("group", Text(people.GroupBy(p => p.Age, p => p.Name).Select(g => g.Key + ":" + string.Join("+", g))) + Text(people.GroupBy(p => p.Age, (a, ps) => a * ps.Count())));
            Show.Line("query", Text(from p in people group p by p.Age into g where g.Count() > 1 orderby g.Key select g.Key + " " + g.Max(p => p.Name)));
            var cities = new[] { ("Oslo", "NO"), ("Rome", "IT"), ("Bern", "CH") };
            Show.Line("join", Text(people.Join(cities, p => p.City, c => c.Item1, (p, c) => p.Name + c.Item2)) + Text(cities.GroupJoin(people, c => c.Item1, p => p.City, (c, ps) => c.Item2 + ps.Count())));
            Show.Line("query", Text(from p in people join c in cities on p.City equals c.Item1 into found from f in found.DefaultIfEmpty() select p.Name + f.Item2));
            var lookup = people.ToLookup(p => p.City, p => p.Name);
            Show.Line("lookup", lookup.Count + Text(lookup["Rome"]) + Text(lookup["none"]) + lookup.Contains(null) + lookup.Contains("x"));
        }

        private static void Results()
        {
            int[] n = { 5, 3, 8, 1, 9, 2 };
            Show.Line("collections", Text(n.ToList()) + Text(n.ToArray()) + Text(n.ToHashSet()) + Text(people.ToDictionary(p => p.Name, p => p.Age)) + people.ToDictionary(p => p.Name)["Bob"].Age);
            Show.Line("first", n.First() + " " + n.First(x => x > 5) + " " + n.FirstOrDefault(x => x > 50) + " " + n.Last() + " " + n.Last(x => x > 5) + " " + (people.LastOrDefault(p => p.Age > 90) == null) + " " + n.Single(x => x == 9) + " " + n.SingleOrDefault(x => x == 0) + " " + n.ElementAt(2) + " " + n.Where(x => x > 2).ElementAt(1) + " " + n.ElementAtOrDefault(20));
            Show.Line("fails", Fails(() => new int[0].First()) + "|" + Fails(() => n.First(x => x > 50)) + "|" + Fails(() => n.Single()) + "|" + Fails(() => n.Single(x => x > 5)) + "|" + Fails(() => n.ElementAt(9)) + "|" + Fails(() => new int[0].Max()) + "|" + Fails(() => new int[0].Average()) + "|" + Fails(() => ((int[])null).Where(x => true)) + "|" + Fails(() => n.Select((Func<int, int>)null)));
            Show.Line("tests", n.Any() + " " + n.Any(x => x > 8) + " " + n.All(x => x > 0) + " " + n.Contains(8) + " " + n.Where(x => x > 0).Contains(80) + " " + n.SequenceEqual(n.ToList()) + " " + n.SequenceEqual(n.Skip(1)));
            Show.Line("counts", n.Count() + " " + n.Count(x => x > 4) + " " + n.Where(x => x > 4).LongCount());
            Show.Line("sums", n.Sum() + " " + people.Sum(p => p.Age) + " " + n.Min() + n.Max() + people.Min(p => p.Name) + people.Max(p => p.City) + " " + new long[] { 1L << 40, 5 }.Sum());
            Show.Line("average", n.Average());
            Show.Line("average", new[] { 1.5, 2.25 }.Average());
            Show.Line("sum", new[] { 1.5f, 2.25f }.Sum());
            Show.Line("average", people.Average(p => p.Age));
            int?[] some = { 1, null, 5 };
            Show.Line("nullable", some.Sum() + " " + some.Max() + " " + some.Min() + " " + new int?[] { null }.Max() + (new int?[] { null }.Average() == null) + new int?[] { null }.Sum());
            Show.Line("overflow", Fails(() => new[] { int.MaxValue, 1 }.Sum()));
            Show.Line("aggregate", n.Aggregate((a, b) => a * 2 + b) + " " + n.Aggregate("", (s, x) => s + x) + " " + n.Aggregate(0, (s, x) => s + x, s => "sum " + s));
            Show.Line("smallest", new[] { 2.5, -1, 7 }.Min());
            Show.Line("largest", new[] { "b", null, "c" }.Max());
        }

        public static void Run()
        {
            Elements();
            Order();
            Groups();
            Results();
        }
    }
}
