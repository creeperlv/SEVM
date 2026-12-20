using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Sevm.Format;

/// <summary>
/// Signatures of modules: a detached CMS SignedData (RFC 5652) with SHA-256, one signer and its certificate.
/// The signed attributes contain the hash of the certificate (RFC 5035), so that nothing in the file can change.
/// </summary>
public static class Signing
{
    private const string
        Data = "1.2.840.113549.1.7.1",
        SignedData = "1.2.840.113549.1.7.2",
        ContentType = "1.2.840.113549.1.9.3",
        MessageDigest = "1.2.840.113549.1.9.4",
        SigningCertificate = "1.2.840.113549.1.9.16.2.47",
        Sha256 = "2.16.840.1.101.3.4.2.1",
        Rsa = "1.2.840.113549.1.1.1",
        EcdsaSha256 = "1.2.840.10045.4.3.2";

    private static readonly Asn1Tag Context0 = new(TagClass.ContextSpecific, 0, true);

    /// <summary>Signs a module with the key of the certificate. The module must not change afterwards.</summary>
    public static void Sign(SefFile file, X509Certificate2 certificate)
    {
        byte[] content = file.GetSignedBytes(true);
        byte[] attributes = Attributes(content, certificate);
        string algorithm;
        byte[] value;
        using (RSA? rsa = certificate.GetRSAPrivateKey())
        using (ECDsa? ecdsa = certificate.GetECDsaPrivateKey())
        {
            if (rsa != null)
                (algorithm, value) = (Rsa, rsa.SignData(attributes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
            else if (ecdsa != null)
                (algorithm, value) = (EcdsaSha256, ecdsa.SignData(attributes, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
            else
                throw new CryptographicException("the certificate has no private RSA or ECDSA key");
        }

        var w = new AsnWriter(AsnEncodingRules.DER);
        using (w.PushSequence())
        {
            w.WriteObjectIdentifier(SignedData);
            using (w.PushSequence(Context0))
            using (w.PushSequence())
            {
                w.WriteInteger(1);
                using (w.PushSetOf())
                    Algorithm(w, Sha256);
                using (w.PushSequence())
                    w.WriteObjectIdentifier(Data);
                using (w.PushSetOf(Context0))
                    w.WriteEncodedValue(certificate.RawData);
                using (w.PushSetOf())
                using (w.PushSequence())
                {
                    w.WriteInteger(1);
                    IssuerAndSerial(w, certificate);
                    Algorithm(w, Sha256);
                    byte[] implicitSet = [.. attributes];
                    implicitSet[0] = 0xA0; /* [0] IMPLICIT instead of SET OF */
                    w.WriteEncodedValue(implicitSet);
                    Algorithm(w, algorithm);
                    w.WriteOctetString(value);
                }
            }
        }
        file.Signature = w.Encode();
    }

    /// <summary>
    /// Checks that the file is what the owner of the certificate signed, and returns the certificate.
    /// Whether to trust the certificate is up to the caller.
    /// </summary>
    public static X509Certificate2 Verify(SefFile file)
    {
        if (file.Signature == null)
            throw new CryptographicException("the module is not signed");
        byte[] content = file.GetSignedBytes(true);
        try
        {
            return Verify(file.Signature, content);
        }
        catch (AsnContentException e)
        {
            throw new CryptographicException("the signature is malformed", e);
        }
    }

    private static X509Certificate2 Verify(byte[] signature, byte[] content)
    {
        var outer = new AsnReader(signature, AsnEncodingRules.DER);
        AsnReader info = outer.ReadSequence();
        outer.ThrowIfNotEmpty();
        Expect(info.ReadObjectIdentifier() == SignedData, "it is no SignedData");
        AsnReader wrapper = info.ReadSequence(Context0);
        info.ThrowIfNotEmpty();
        AsnReader signed = wrapper.ReadSequence();
        wrapper.ThrowIfNotEmpty();

        Expect(signed.ReadInteger() == 1, "unknown version");
        AsnReader digests = signed.ReadSetOf();
        Expect(ReadAlgorithm(digests) == Sha256, "only SHA-256 is supported");
        digests.ThrowIfNotEmpty();
        AsnReader type = signed.ReadSequence();
        Expect(type.ReadObjectIdentifier() == Data && !type.HasData, "it is not detached");
        AsnReader certificates = signed.ReadSetOf(Context0);
        X509Certificate2 certificate = X509CertificateLoader.LoadCertificate(certificates.ReadEncodedValue().Span);
        try
        {
            Expect(!certificates.HasData, "more than one certificate");
            AsnReader signers = signed.ReadSetOf();
            signed.ThrowIfNotEmpty();
            AsnReader signer = signers.ReadSequence();
            Expect(!signers.HasData, "more than one signer");

            Expect(signer.ReadInteger() == 1, "unknown version of the signer");
            var id = new AsnWriter(AsnEncodingRules.DER);
            IssuerAndSerial(id, certificate);
            Expect(signer.ReadEncodedValue().Span.SequenceEqual(id.Encode()), "the certificate is not that of the signer");
            Expect(ReadAlgorithm(signer) == Sha256, "only SHA-256 is supported");
            byte[] attributes = signer.ReadEncodedValue().ToArray();
            Expect(attributes[0] == 0xA0, "it has no signed attributes");
            attributes[0] = 0x31;
            string algorithm = ReadAlgorithm(signer);
            byte[] value = signer.ReadOctetString();
            signer.ThrowIfNotEmpty();

            CheckAttributes(attributes, content, certificate);
            using RSA? rsa = certificate.GetRSAPublicKey();
            using ECDsa? ecdsa = certificate.GetECDsaPublicKey();
            bool ok = algorithm switch
            {
                Rsa when rsa != null => rsa.VerifyData(attributes, value, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1),
                EcdsaSha256 when ecdsa != null => ecdsa.VerifyData(attributes, value, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence),
                _ => throw new CryptographicException("the signature algorithm is not supported")
            };
            Expect(ok, "it does not match the certificate");
            return certificate;
        }
        catch
        {
            certificate.Dispose();
            throw;
        }
    }

    private static void Expect(bool condition, string problem)
    {
        if (!condition)
            throw new CryptographicException("the signature is invalid: " + problem);
    }

    /* Other tools add attributes such as the time. They are signed, too. */
    private static void CheckAttributes(byte[] encoded, byte[] content, X509Certificate2 certificate)
    {
        AsnReader set = new AsnReader(encoded, AsnEncodingRules.DER).ReadSetOf();
        var seen = new HashSet<string>();
        while (set.HasData)
        {
            AsnReader attribute = set.ReadSequence();
            string type = attribute.ReadObjectIdentifier();
            AsnReader values = attribute.ReadSetOf();
            attribute.ThrowIfNotEmpty();
            Expect(seen.Add(type), "an attribute occurs twice");
            if (type == ContentType)
                Expect(values.ReadObjectIdentifier() == Data, "wrong content type");
            else if (type == MessageDigest)
                Expect(values.ReadOctetString().AsSpan().SequenceEqual(SHA256.HashData(content)), "the module was changed");
            else if (type == SigningCertificate)
            {
                AsnReader first = values.ReadSequence().ReadSequence().ReadSequence();
                if (first.PeekTag().HasSameClassAndValue(Asn1Tag.Sequence))
                    Expect(ReadAlgorithm(first) == Sha256, "only SHA-256 is supported");
                Expect(first.ReadOctetString().AsSpan().SequenceEqual(SHA256.HashData(certificate.RawData)), "the certificate was changed");
            }
            else
                continue;
            values.ThrowIfNotEmpty();
        }
        Expect(seen.Contains(ContentType) && seen.Contains(MessageDigest) && seen.Contains(SigningCertificate), "an attribute is missing");
    }

    private static byte[] Attributes(byte[] content, X509Certificate2 certificate)
    {
        var w = new AsnWriter(AsnEncodingRules.DER);
        using (w.PushSetOf())
        {
            using (w.PushSequence())
            {
                w.WriteObjectIdentifier(ContentType);
                using (w.PushSetOf())
                    w.WriteObjectIdentifier(Data);
            }
            using (w.PushSequence())
            {
                w.WriteObjectIdentifier(MessageDigest);
                using (w.PushSetOf())
                    w.WriteOctetString(SHA256.HashData(content));
            }
            using (w.PushSequence())
            {
                w.WriteObjectIdentifier(SigningCertificate);
                using (w.PushSetOf())
                using (w.PushSequence()) /* SigningCertificateV2 */
                using (w.PushSequence()) /* certs */
                using (w.PushSequence()) /* ESSCertIDv2; SHA-256 is the default */
                    w.WriteOctetString(SHA256.HashData(certificate.RawData));
            }
        }
        return w.Encode();
    }

    private static void IssuerAndSerial(AsnWriter w, X509Certificate2 certificate)
    {
        /* Copied, because certificates with a serial number that is not proper DER exist. */
        AsnReader tbs = new AsnReader(certificate.RawDataMemory, AsnEncodingRules.BER).ReadSequence().ReadSequence();
        if (tbs.PeekTag().HasSameClassAndValue(Context0))
            tbs.ReadEncodedValue();
        ReadOnlyMemory<byte> serial = tbs.ReadEncodedValue();
        tbs.ReadEncodedValue(); /* algorithm */
        using (w.PushSequence())
        {
            w.WriteEncodedValue(tbs.ReadEncodedValue().Span);
            w.WriteEncodedValue(serial.Span);
        }
    }

    private static void Algorithm(AsnWriter w, string id)
    {
        using (w.PushSequence())
        {
            w.WriteObjectIdentifier(id);
            if (id == Rsa)
                w.WriteNull();
        }
    }

    private static string ReadAlgorithm(AsnReader r)
    {
        AsnReader a = r.ReadSequence();
        string id = a.ReadObjectIdentifier();
        if (a.HasData)
            a.ReadNull();
        a.ThrowIfNotEmpty();
        return id;
    }
}
