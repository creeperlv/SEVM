// The garbage collector: builds many trees, and nothing has to be freed.
//; out: 500 trees with 63 nodes each
//; out: the first tree still has 63 nodes
//; out: collected, less than 4 KB in use
//; expect: exit 0
using System;

public class Tree
{
    private readonly Tree left, right;

    public Tree(int depth)
    {
        if (depth > 1)
        {
            left = new Tree(depth - 1);
            right = new Tree(depth - 1);
        }
    }

    public int Count() => 1 + (left == null ? 0 : left.Count() + right.Count());
}

public static class Program
{
    private static Tree first;

    private static int CountNodes(int trees, int depth)
    {
        int nodes = 0;
        for (int i = 0; i < trees; i++)
            nodes += new Tree(depth).Count(); /* nothing refers to the tree afterwards */
        return nodes;
    }

    public static void Main()
    {
        const int trees = 500, depth = 6;
        first = new Tree(depth);
        int nodes = CountNodes(trees, depth);
        Console.WriteLine(trees.ToString() + " trees with " + (nodes / trees).ToString() + " nodes each");
        Console.WriteLine("the first tree still has " + first.Count().ToString() + " nodes");
        bool collected = GC.CollectionCount(0) > 0;
        long used = GC.GetTotalMemory(true); /* collects now */
        Console.WriteLine((collected ? "collected" : "not collected") + ", " + (used < 4096 ? "less" : "more") + " than 4 KB in use");
    }
}
