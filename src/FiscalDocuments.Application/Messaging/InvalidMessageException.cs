namespace FiscalDocuments.Application.Messaging;

/// <summary>Falha permanente: repetir a mensagem não muda o resultado, então ela vai direto para a DLQ.</summary>
public sealed class InvalidMessageException(string message, Exception? inner = null) : Exception(message, inner);
