using System.Text.Json.Serialization;

namespace FiscalDocuments.Domain;

/// <summary>Particularidades de cada documento, separadas dos dados comuns usados em filtros.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(NfeDetails), "NFE")]
[JsonDerivedType(typeof(CteDetails), "CTE")]
[JsonDerivedType(typeof(NfseDetails), "NFSE")]
public abstract record DocumentDetails;

public sealed record NfeDetails(
    string OperationNature,
    int ItemCount,
    decimal ProductsAmount,
    decimal IcmsAmount,
    string? AuthorizationProtocol) : DocumentDetails;

public sealed record CteDetails(
    string Cfop,
    string Modal,
    string OriginCity,
    string OriginUf,
    string DestinationCity,
    string DestinationUf,
    decimal? CargoAmount,
    string? AuthorizationProtocol) : DocumentDetails;

public sealed record NfseDetails(
    string IssuingMunicipalityCode,
    string NationalTaxationCode,
    string DpsNumber,
    DateOnly CompetenceDate,
    decimal ServiceAmount) : DocumentDetails;
