using System.Security.Cryptography;
using System.Text;
using FiscalDocuments.Infrastructure.Messaging;
using FiscalDocuments.Infrastructure.Security;

namespace FiscalDocuments.UnitTests;

public class ContentProtectorTests
{
    private static readonly Guid DocumentId = Guid.NewGuid();
    private readonly ContentProtector _protector = new(RandomNumberGenerator.GetBytes(32));

    [Test]
    public void Round_trips_and_hides_the_content()
    {
        var content = Encoding.UTF8.GetBytes("<xml>dado sensível</xml>");

        var protectedContent = _protector.Protect(DocumentId, content);

        Encoding.UTF8.GetString(protectedContent).ShouldNotContain("dado");
        _protector.Unprotect(DocumentId, protectedContent).ShouldBe(content);
        _protector.Protect(DocumentId, content).ShouldNotBe(protectedContent, "o nonce deve mudar a cada operação");
    }

    [Test]
    public void Detects_tampering_wrong_document_and_wrong_key()
    {
        var protectedContent = _protector.Protect(DocumentId, "conteúdo"u8);
        var tampered = protectedContent.ToArray();
        tampered[^1] ^= 1;

        Should.Throw<CryptographicException>(() => _protector.Unprotect(DocumentId, tampered));
        Should.Throw<CryptographicException>(() => _protector.Unprotect(Guid.NewGuid(), protectedContent));
        Should.Throw<CryptographicException>(() => new ContentProtector(RandomNumberGenerator.GetBytes(32)).Unprotect(DocumentId, protectedContent));
    }

    [Test]
    public void Requires_a_256_bit_key() => Should.Throw<ArgumentException>(() => new ContentProtector(new byte[16]));
}

public class RetryPolicyTests
{
    [Test]
    public void Delays_grow_exponentially()
    {
        var topology = new Topology(new RabbitMqOptions());

        Enumerable.Range(1, 4).Select(retry => topology.RetryDelay(retry).TotalSeconds).ShouldBe([5, 20, 80, 320]);
        topology.RetryQueue(2).ShouldBe("fiscal.documents.summary.retry.20000ms");
    }

    [TestCase("", false)]
    [TestCase("http://localhost", false)]
    [TestCase("amqp://localhost:5672", true)]
    [TestCase("amqps://broker", true)]
    public void Uri_must_be_amqp(string uri, bool expected) => new RabbitMqOptions { Uri = uri }.IsValid().ShouldBe(expected);
}
