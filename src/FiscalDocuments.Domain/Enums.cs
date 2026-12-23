namespace FiscalDocuments.Domain;

public enum DocumentType
{
    NFE = 1,
    CTE = 2,
    NFSE = 3,
}

public enum ProcessingStatus
{
    /// <summary>XML validado e persistido; evento gravado no Outbox.</summary>
    Received = 1,

    /// <summary>O consumidor gerou o resumo do documento.</summary>
    Completed = 2,

    /// <summary>O consumidor esgotou as tentativas e a mensagem foi para a DLQ.</summary>
    Failed = 3,
}
