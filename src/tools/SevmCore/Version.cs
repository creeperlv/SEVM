namespace System
{
    /// <summary>`major.minor[.build[.revision]]`. A part that is not there is -1.</summary>
    public sealed class Version : ICloneable, IComparable, IComparable<Version>, IEquatable<Version>
    {
        public int Major { get; }
        public int Minor { get; }
        public int Build { get; } = -1;
        public int Revision { get; } = -1;

        public Version() { }

        public Version(int major, int minor)
        {
            Check(major, "major");
            Check(minor, "minor");
            Major = major;
            Minor = minor;
        }

        public Version(int major, int minor, int build) : this(major, minor)
        {
            Check(build, "build");
            Build = build;
        }

        public Version(int major, int minor, int build, int revision) : this(major, minor, build)
        {
            Check(revision, "revision");
            Revision = revision;
        }

        public Version(string version)
        {
            Version v = Parse(version);
            Major = v.Major;
            Minor = v.Minor;
            Build = v.Build;
            Revision = v.Revision;
        }

        private static void Check(int value, string name)
        {
            if (value < 0)
                SevmRuntime.ArgumentOutOfRange(name);
        }

        public static Version Parse(string input)
        {
            if (input == null)
                SevmRuntime.ArgumentNull("input");
            string[] parts = input.Split('.');
            if (parts.Length < 2 || parts.Length > 4)
                throw new ArgumentException("Version string portion was too short or too long.", "input");
            var n = new int[4];
            for (int i = 0; i < parts.Length; i++)
            {
                n[i] = Int32.Parse(parts[i]);
                Check(n[i], "input");
            }
            return parts.Length == 2 ? new Version(n[0], n[1]) : parts.Length == 3 ? new Version(n[0], n[1], n[2]) : new Version(n[0], n[1], n[2], n[3]);
        }

        public static bool TryParse(string input, out Version result)
        {
            result = null;
            string[] parts = (input ?? "").Split('.');
            if (parts.Length < 2 || parts.Length > 4)
                return false;
            foreach (string p in parts)
                if (!Int32.TryParse(p, out int n) || n < 0)
                    return false;
            result = Parse(input);
            return true;
        }

        public object Clone() => this;

        public int CompareTo(Version value)
        {
            if ((object)value == null)
                return 1;
            int c = Major.CompareTo(value.Major);
            if (c == 0)
                c = Minor.CompareTo(value.Minor);
            if (c == 0)
                c = Build.CompareTo(value.Build);
            return c != 0 ? c : Revision.CompareTo(value.Revision);
        }

        public int CompareTo(object version)
        {
            if (version != null && !(version is Version))
                throw new ArgumentException("Object must be of type Version.");
            return CompareTo((Version)version);
        }

        public bool Equals(Version obj) => (object)obj != null && CompareTo(obj) == 0;
        public override bool Equals(object obj) => Equals(obj as Version);
        public override int GetHashCode() => (Major << 24) ^ (Minor << 16) ^ (Build << 8) ^ Revision;
        public static bool operator ==(Version v1, Version v2) => (object)v1 == null ? (object)v2 == null : v1.Equals(v2);
        public static bool operator !=(Version v1, Version v2) => !(v1 == v2);
        public static bool operator <(Version v1, Version v2) => (object)v1 == null ? (object)v2 != null : v1.CompareTo(v2) < 0;
        public static bool operator >(Version v1, Version v2) => v2 < v1;
        public static bool operator <=(Version v1, Version v2) => !(v2 < v1);
        public static bool operator >=(Version v1, Version v2) => !(v1 < v2);

        public override string ToString() => ToString(Build < 0 ? 2 : Revision < 0 ? 3 : 4);

        public string ToString(int fieldCount)
        {
            if (fieldCount < 0 || fieldCount > (Build < 0 ? 2 : Revision < 0 ? 3 : 4))
                SevmRuntime.ArgumentOutOfRange("fieldCount");
            string s = "";
            for (int i = 0; i < fieldCount; i++)
                s += (i == 0 ? "" : ".") + (i == 0 ? Major : i == 1 ? Minor : i == 2 ? Build : Revision);
            return s;
        }
    }
}
