using Benlirad.Domain.Enums;

namespace Benlirad.Application.DTOs;

// ── Document DTOs ──
public record DocumentDto(
    int Id,
    string FileName,
    string ContentType,
    long FileSize,
    DocumentType DocumentType,
    int? BicycleId,
    int? PurchaseId,
    int? SaleId,
    DateTime CreatedAt
);

public record DocumentUploadDto(
    DocumentType DocumentType,
    int? BicycleId,
    int? PurchaseId,
    int? SaleId
);

