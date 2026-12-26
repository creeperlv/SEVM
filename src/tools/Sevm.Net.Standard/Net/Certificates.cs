using System.Collections;
using System.Collections.Generic;
using System.Text;

namespace System.Security.Cryptography
{
    public class CryptographicException : SystemException
    {
        public CryptographicException() : base("Error occurred during a cryptographic operation.") { }
        public CryptographicException(string message) : base(message) { }
        public CryptographicException(string message, Exception inner) : base(message, inner) { }
    }
}

namespace System.Security.Cryptography.X509Certificates
{
    /// <summary>The bytes of a certificate. The library does not look into them; the TLS of the host does.</summary>
    public class X509Certificate : IDisposable
    {
        private readonly byte[] der;

        /// <summary>The binary form (DER) or the text form (PEM)</summary>
        public X509Certificate(byte[] data)
        {
            if (data == null || data.Length == 0)
                throw new ArgumentException("Array may not be empty or null.", "data");
            der = data[0] == 0x30 ? (byte[])data.Clone() : Pem.Next(Encoding.ASCII.GetString(data), 0, out _);
            if (der == null)
                throw new CryptographicException("Cannot find the requested object.");
        }

        public virtual byte[] GetRawCertData() => (byte[])der.Clone();
        internal byte[] Der => der;

        public virtual bool Equals(X509Certificate other) => other != null && der.AsSpanEquals(other.der);
        public override bool Equals(object obj) => obj is X509Certificate c && Equals(c);

        public override int GetHashCode()
        {
            int hash = der.Length;
            for (int i = Math.Max(0, der.Length - 16); i < der.Length; i++) /* the signature */
                hash = hash * 31 + der[i];
            return hash;
        }

        public void Dispose() { }
    }

    public class X509Certificate2 : X509Certificate
    {
        public X509Certificate2(byte[] rawData) : base(rawData) { }

        public byte[] RawData => GetRawCertData();
        public static X509Certificate2 CreateFromPem(string certPem) => new X509Certificate2(Pem.Next(certPem, 0, out _) ?? throw new CryptographicException("The PEM is not valid."));
        public string ExportCertificatePem() => Pem.Of(Der);
    }

    public static class X509CertificateLoader
    {
        public static X509Certificate2 LoadCertificate(byte[] data) => new X509Certificate2(data);
        public static X509Certificate2 LoadCertificateFromFile(string path) => new X509Certificate2(IO.File.ReadAllBytes(path));
    }

    internal static class Pem
    {
        private const string Begin = "-----BEGIN CERTIFICATE-----", End = "-----END CERTIFICATE-----";

        internal static bool AsSpanEquals(this byte[] a, byte[] b)
        {
            if (a.Length != b.Length)
                return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i])
                    return false;
            return true;
        }

        /// <summary>The next certificate from this position on, or null</summary>
        internal static byte[] Next(string pem, int from, out int after)
        {
            after = pem.Length;
            int start = pem.IndexOf(Begin, from, StringComparison.Ordinal), end = start < 0 ? -1 : pem.IndexOf(End, start, StringComparison.Ordinal);
            if (end < 0)
                return null;
            after = end + End.Length;
            try
            {
                return Convert.FromBase64String(pem.Substring(start + Begin.Length, end - start - Begin.Length));
            }
            catch (FormatException e)
            {
                throw new CryptographicException("The PEM is not valid.", e);
            }
        }

        internal static string Of(byte[] der)
        {
            string s = Convert.ToBase64String(der);
            var b = new StringBuilder(Begin).Append('\n');
            for (int i = 0; i < s.Length; i += 64)
                b.Append(s.Substring(i, Math.Min(64, s.Length - i))).Append('\n');
            return b.Append(End).ToString();
        }
    }

    public class X509Certificate2Collection : IEnumerable<X509Certificate2>
    {
        private readonly List<X509Certificate2> list = new List<X509Certificate2>();

        public X509Certificate2Collection() { }
        public X509Certificate2Collection(X509Certificate2 certificate) { Add(certificate); }

        public int Count => list.Count;
        public X509Certificate2 this[int index] => list[index];

        public int Add(X509Certificate2 certificate)
        {
            if (certificate == null)
                UrtRuntime.ArgumentNull("certificate");
            list.Add(certificate);
            return list.Count - 1;
        }

        public void Clear() => list.Clear();

        /// <summary>Adds all certificates in the text.</summary>
        public void ImportFromPem(string certPem)
        {
            for (int at = 0; at < certPem.Length;)
            {
                byte[] der = Pem.Next(certPem, at, out at);
                if (der != null)
                    list.Add(new X509Certificate2(der));
            }
        }

        public void ImportFromPemFile(string certPemFilePath) => ImportFromPem(IO.File.ReadAllText(certPemFilePath));
        public IEnumerator<X509Certificate2> GetEnumerator() => list.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => list.GetEnumerator();
    }

    public enum X509ChainTrustMode { System, CustomRootTrust }

    public enum X509RevocationMode { NoCheck, Online, Offline }

    /// <summary>Which roots to trust</summary>
    public sealed class X509ChainPolicy
    {
        public X509ChainTrustMode TrustMode { get; set; }

        /// <summary>Always NoCheck. Nothing here finds out whether a certificate has been revoked.</summary>
        public X509RevocationMode RevocationMode
        {
            get => X509RevocationMode.NoCheck;
            set
            {
                if (value != X509RevocationMode.NoCheck)
                    throw new NotSupportedException("Certificates are not checked for revocation.");
            }
        }

        public X509Certificate2Collection CustomTrustStore { get; } = new X509Certificate2Collection();
    }

    /// <summary>For the parameter of validation functions, where it is always null</summary>
    public class X509Chain
    {
        internal X509Chain() { }
    }
}
