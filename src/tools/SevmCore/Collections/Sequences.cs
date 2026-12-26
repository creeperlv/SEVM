namespace System.Collections.Generic
{
    public class Stack<T> : IReadOnlyCollection<T>, ICollection
    {
        private T[] items;
        private int size, version;

        public Stack() { items = Array.Empty<T>(); }

        public Stack(int capacity)
        {
            if (capacity < 0)
                SevmRuntime.NegativeCapacity("capacity");
            items = new T[capacity];
        }

        public Stack(IEnumerable<T> collection)
        {
            var list = new List<T>(collection);
            items = list.items;
            size = list.size;
        }

        public int Count => size;

        public void Push(T item)
        {
            if (size == items.Length)
                Array.Resize(ref items, size == 0 ? 4 : size * 2);
            items[size++] = item;
            version++;
        }

        private void CheckEmpty()
        {
            if (size == 0)
                SevmRuntime.IsEmpty("Stack");
        }

        public T Peek()
        {
            CheckEmpty();
            return items[size - 1];
        }

        public T Pop()
        {
            CheckEmpty();
            version++;
            T item = items[--size];
            items[size] = default(T);
            return item;
        }

        public bool TryPeek(out T result)
        {
            result = size == 0 ? default(T) : items[size - 1];
            return size != 0;
        }

        public bool TryPop(out T result)
        {
            bool any = size != 0;
            result = any ? Pop() : default(T);
            return any;
        }

        public void Clear()
        {
            Array.Clear(items, 0, size);
            size = 0;
            version++;
        }

        public bool Contains(T item) => size != 0 && Array.LastIndexOf(items, item, size - 1, size) >= 0;

        public void CopyTo(T[] array, int arrayIndex)
        {
            SevmRuntime.CheckTarget(array, arrayIndex, size);
            for (int i = 0; i < size; i++)
                array[arrayIndex + i] = items[size - 1 - i];
        }

        public T[] ToArray()
        {
            var result = new T[size];
            CopyTo(result, 0);
            return result;
        }

        public void TrimExcess() => Array.Resize(ref items, size);

        public Enumerator GetEnumerator() => new Enumerator(this);
        IEnumerator<T> IEnumerable<T>.GetEnumerator() => new Enumerator(this);
        IEnumerator IEnumerable.GetEnumerator() => new Enumerator(this);
        object ICollection.SyncRoot => this;
        bool ICollection.IsSynchronized => false;
        void ICollection.CopyTo(Array array, int index) => SevmRuntime.CopyToUnknown();

        public struct Enumerator : IEnumerator<T>
        {
            private readonly Stack<T> stack;
            private readonly int version;
            private int at; /* -2: not started, -1: at the end */

            internal Enumerator(Stack<T> stack)
            {
                this.stack = stack;
                version = stack.version;
                at = -2;
            }

            public T Current
            {
                get
                {
                    if (at < 0)
                        SevmRuntime.NoCurrent();
                    return stack.items[at];
                }
            }

            object IEnumerator.Current => Current;

            public bool MoveNext()
            {
                if (version != stack.version)
                    SevmRuntime.Modified();
                if (at != -1)
                    at = at == -2 ? stack.size - 1 : at - 1;
                return at >= 0;
            }

            void IEnumerator.Reset()
            {
                if (version != stack.version)
                    SevmRuntime.Modified();
                at = -2;
            }

            public void Dispose() { at = -1; }
        }
    }

    public class Queue<T> : IReadOnlyCollection<T>, ICollection
    {
        private T[] items;
        private int head, size, version;

        public Queue() { items = Array.Empty<T>(); }

        public Queue(int capacity)
        {
            if (capacity < 0)
                SevmRuntime.NegativeCapacity("capacity");
            items = new T[capacity];
        }

        public Queue(IEnumerable<T> collection)
        {
            var list = new List<T>(collection);
            items = list.items;
            size = list.size;
        }

        public int Count => size;

        /* The place of an element, counted from the first one */
        private int At(int i)
        {
            int at = head + i;
            return at >= items.Length ? at - items.Length : at;
        }

        public void Enqueue(T item)
        {
            if (size == items.Length)
                SetCapacity(size == 0 ? 4 : size * 2);
            items[At(size)] = item;
            size++;
            version++;
        }

        private void SetCapacity(int capacity)
        {
            var larger = new T[capacity];
            CopyTo(larger, 0);
            items = larger;
            head = 0;
        }

        private void CheckEmpty()
        {
            if (size == 0)
                SevmRuntime.IsEmpty("Queue");
        }

        public T Peek()
        {
            CheckEmpty();
            return items[head];
        }

        public T Dequeue()
        {
            CheckEmpty();
            T item = items[head];
            items[head] = default(T);
            head = At(1);
            size--;
            version++;
            return item;
        }

        public bool TryPeek(out T result)
        {
            result = size == 0 ? default(T) : items[head];
            return size != 0;
        }

        public bool TryDequeue(out T result)
        {
            bool any = size != 0;
            result = any ? Dequeue() : default(T);
            return any;
        }

        public void Clear()
        {
            Array.Clear(items, 0, items.Length);
            head = size = 0;
            version++;
        }

        public bool Contains(T item)
        {
            for (int i = 0; i < size; i++)
                if (SevmRuntime.AreEqual(items[At(i)], item))
                    return true;
            return false;
        }

        public void CopyTo(T[] array, int arrayIndex)
        {
            SevmRuntime.CheckTarget(array, arrayIndex, size);
            int first = items.Length - head < size ? items.Length - head : size;
            Array.Move(items, head, array, arrayIndex, first);
            Array.Move(items, 0, array, arrayIndex + first, size - first);
        }

        public T[] ToArray()
        {
            var result = new T[size];
            CopyTo(result, 0);
            return result;
        }

        public void TrimExcess() => SetCapacity(size);

        public Enumerator GetEnumerator() => new Enumerator(this);
        IEnumerator<T> IEnumerable<T>.GetEnumerator() => new Enumerator(this);
        IEnumerator IEnumerable.GetEnumerator() => new Enumerator(this);
        object ICollection.SyncRoot => this;
        bool ICollection.IsSynchronized => false;
        void ICollection.CopyTo(Array array, int index) => SevmRuntime.CopyToUnknown();

        public struct Enumerator : IEnumerator<T>
        {
            private readonly Queue<T> queue;
            private readonly int version;
            private int at; /* -1: not started, -2: at the end */

            internal Enumerator(Queue<T> queue)
            {
                this.queue = queue;
                version = queue.version;
                at = -1;
            }

            public T Current
            {
                get
                {
                    if (at < 0)
                        SevmRuntime.NoCurrent();
                    return queue.items[queue.At(at)];
                }
            }

            object IEnumerator.Current => Current;

            public bool MoveNext()
            {
                if (version != queue.version)
                    SevmRuntime.Modified();
                if (at != -2 && ++at == queue.size)
                    at = -2;
                return at >= 0;
            }

            void IEnumerator.Reset()
            {
                if (version != queue.version)
                    SevmRuntime.Modified();
                at = -1;
            }

            public void Dispose() { at = -2; }
        }
    }

    public sealed class LinkedListNode<T>
    {
        internal LinkedList<T> list;
        internal LinkedListNode<T> next, previous;

        public LinkedListNode(T value) { Value = value; }
        internal LinkedListNode(LinkedList<T> list, T value) : this(value) { this.list = list; }

        public T Value { get; set; }
        public LinkedList<T> List => list;
        public LinkedListNode<T> Next => next == null || next == list.first ? null : next;
        public LinkedListNode<T> Previous => previous == null || this == list.first ? null : previous;
    }

    /// <summary>The nodes are a circle.</summary>
    public class LinkedList<T> : ICollection<T>, IReadOnlyCollection<T>, ICollection
    {
        internal LinkedListNode<T> first;
        private int count, version;

        public LinkedList() { }

        public LinkedList(IEnumerable<T> collection)
        {
            if (collection == null)
                SevmRuntime.ArgumentNull("collection");
            foreach (T t in collection)
                AddLast(t);
        }

        public int Count => count;
        public LinkedListNode<T> First => first;
        public LinkedListNode<T> Last => first == null ? null : first.previous;

        /* `next` is null only in an empty list. */
        private void Link(LinkedListNode<T> node, LinkedListNode<T> next)
        {
            if (next == null)
                first = node.next = node.previous = node;
            else
            {
                node.next = next;
                node.previous = next.previous;
                next.previous.next = node;
                next.previous = node;
            }
            node.list = this;
            count++;
            version++;
        }

        private void Check(LinkedListNode<T> node)
        {
            if (node == null)
                SevmRuntime.ArgumentNull("node");
            if (node.list != this)
                throw new InvalidOperationException("The LinkedList node does not belong to current LinkedList.");
        }

        private static void CheckNew(LinkedListNode<T> node)
        {
            if (node == null)
                SevmRuntime.ArgumentNull("node");
            if (node.list != null)
                throw new InvalidOperationException("The LinkedList node already belongs to a LinkedList.");
        }

        public void AddFirst(LinkedListNode<T> node)
        {
            CheckNew(node);
            Link(node, first);
            first = node;
        }

        public void AddLast(LinkedListNode<T> node)
        {
            CheckNew(node);
            Link(node, first);
        }

        public void AddAfter(LinkedListNode<T> node, LinkedListNode<T> newNode)
        {
            Check(node);
            CheckNew(newNode);
            Link(newNode, node.next);
        }

        public void AddBefore(LinkedListNode<T> node, LinkedListNode<T> newNode)
        {
            Check(node);
            CheckNew(newNode);
            Link(newNode, node);
            if (node == first)
                first = newNode;
        }

        public LinkedListNode<T> AddFirst(T value)
        {
            var node = new LinkedListNode<T>(value);
            AddFirst(node);
            return node;
        }

        public LinkedListNode<T> AddLast(T value)
        {
            var node = new LinkedListNode<T>(value);
            AddLast(node);
            return node;
        }

        public LinkedListNode<T> AddAfter(LinkedListNode<T> node, T value)
        {
            var added = new LinkedListNode<T>(value);
            AddAfter(node, added);
            return added;
        }

        public LinkedListNode<T> AddBefore(LinkedListNode<T> node, T value)
        {
            var added = new LinkedListNode<T>(value);
            AddBefore(node, added);
            return added;
        }

        public void Remove(LinkedListNode<T> node)
        {
            Check(node);
            if (node.next == node)
                first = null;
            else
            {
                node.next.previous = node.previous;
                node.previous.next = node.next;
                if (first == node)
                    first = node.next;
            }
            node.list = null;
            node.next = node.previous = null;
            count--;
            version++;
        }

        public bool Remove(T value)
        {
            LinkedListNode<T> node = Find(value);
            if (node != null)
                Remove(node);
            return node != null;
        }

        private void CheckEmpty()
        {
            if (first == null)
                throw new InvalidOperationException("The LinkedList is empty.");
        }

        public void RemoveFirst()
        {
            CheckEmpty();
            Remove(first);
        }

        public void RemoveLast()
        {
            CheckEmpty();
            Remove(first.previous);
        }

        public void Clear()
        {
            while (first != null)
                Remove(first);
            version++;
        }

        public LinkedListNode<T> Find(T value)
        {
            for (LinkedListNode<T> n = first; n != null; n = n.Next)
                if (SevmRuntime.AreEqual(n.Value, value))
                    return n;
            return null;
        }

        public LinkedListNode<T> FindLast(T value)
        {
            for (LinkedListNode<T> n = Last; n != null; n = n.Previous)
                if (SevmRuntime.AreEqual(n.Value, value))
                    return n;
            return null;
        }

        public bool Contains(T value) => Find(value) != null;

        public void CopyTo(T[] array, int index)
        {
            SevmRuntime.CheckTarget(array, index, count);
            for (LinkedListNode<T> n = first; n != null; n = n.Next)
                array[index++] = n.Value;
        }

        public Enumerator GetEnumerator() => new Enumerator(this);
        IEnumerator<T> IEnumerable<T>.GetEnumerator() => new Enumerator(this);
        IEnumerator IEnumerable.GetEnumerator() => new Enumerator(this);
        bool ICollection<T>.IsReadOnly => false;
        void ICollection<T>.Add(T value) => AddLast(value);
        object ICollection.SyncRoot => this;
        bool ICollection.IsSynchronized => false;
        void ICollection.CopyTo(Array array, int index) => SevmRuntime.CopyToUnknown();

        public struct Enumerator : IEnumerator<T>
        {
            private readonly LinkedList<T> list;
            private readonly int version;
            private LinkedListNode<T> next;
            private T current;
            private int index;

            internal Enumerator(LinkedList<T> list)
            {
                this.list = list;
                version = list.version;
                next = list.first;
                current = default(T);
                index = 0;
            }

            public T Current => current;

            object IEnumerator.Current
            {
                get
                {
                    if (index == 0 || index == list.count + 1)
                        SevmRuntime.NoCurrent();
                    return current;
                }
            }

            public bool MoveNext()
            {
                if (version != list.version)
                    SevmRuntime.Modified();
                if (next == null)
                {
                    index = list.count + 1;
                    return false;
                }
                index++;
                current = next.Value;
                next = next.Next;
                return true;
            }

            void IEnumerator.Reset()
            {
                if (version != list.version)
                    SevmRuntime.Modified();
                next = list.first;
                current = default(T);
                index = 0;
            }

            public void Dispose() { }
        }
    }
}
