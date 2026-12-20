// Counts the words of a file, or of standard input.
//; file: text.txt|the quick fox and the dog and the cat
//; args: text.txt
//; out: 9 words, 6 different
//; out: 3 the
//; out: 2 and
//; out: 1 quick
//; out: 1 fox
//; out: 1 dog
//; out: 1 cat
//; expect: exit 0
using System;
using System.IO;
using sevmciltcore;

public sealed class Entry
{
    public string Word;
    public int Count;
    public int Order;
    public Entry Next;
}

/// <summary>A hash table. Generic collections are not available.</summary>
public sealed class WordTable
{
    private Entry[] buckets = new Entry[16];
    public int Count { get; private set; }

    public void Add(string word)
    {
        int bucket = (word.GetHashCode() & int.MaxValue) % buckets.Length;
        for (Entry e = buckets[bucket]; e != null; e = e.Next)
        {
            if (e.Word != word)
                continue;
            e.Count++;
            Memory.Free(word); // there is no garbage collector
            return;
        }
        buckets[bucket] = new Entry { Word = word, Count = 1, Order = Count++, Next = buckets[bucket] };
        if (Count > buckets.Length)
            Grow();
    }

    private void Grow()
    {
        Entry[] old = buckets;
        buckets = new Entry[old.Length * 2];
        foreach (Entry first in old)
        {
            for (Entry e = first, next; e != null; e = next)
            {
                next = e.Next;
                int bucket = (e.Word.GetHashCode() & int.MaxValue) % buckets.Length;
                e.Next = buckets[bucket];
                buckets[bucket] = e;
            }
        }
        Memory.Free(old);
    }

    /// <summary>All entries, the most frequent first, then in the order of the text.</summary>
    public Entry[] Sorted()
    {
        var result = new Entry[Count];
        int n = 0;
        foreach (Entry first in buckets)
        {
            for (Entry e = first; e != null; e = e.Next)
            {
                int i = n++;
                for (; i > 0 && IsBefore(e, result[i - 1]); i--)
                    result[i] = result[i - 1];
                result[i] = e;
            }
        }
        return result;
    }

    private static bool IsBefore(Entry a, Entry b) => a.Count != b.Count ? a.Count > b.Count : a.Order < b.Order;
}

public static class Program
{
    private static int AddWords(WordTable table, string text)
    {
        int words = 0, start = 0;
        for (int i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && !char.IsWhiteSpace(text[i]))
                continue;
            if (i > start)
            {
                table.Add(text.Substring(start, i - start));
                words++;
            }
            start = i + 1;
        }
        return words;
    }

    public static int Main(string[] args)
    {
        var table = new WordTable();
        int words = 0;
        if (args.Length > 0)
        {
            if (!File.Exists(args[0]))
            {
                Console.Error.WriteLine("cannot find " + args[0]);
                return 1;
            }
            words = AddWords(table, File.ReadAllText(args[0]));
        }
        else
        {
            for (string line = Console.ReadLine(); line != null; line = Console.ReadLine())
                words += AddWords(table, line);
        }
        Console.WriteLine(words.ToString() + " words, " + table.Count.ToString() + " different");
        foreach (Entry e in table.Sorted())
            Console.WriteLine(e.Count.ToString() + " " + e.Word);
        return 0;
    }
}
