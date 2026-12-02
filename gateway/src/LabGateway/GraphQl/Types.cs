namespace LabGateway.GraphQl;

public sealed record PatientDto(
    string Id,
    string? Mrn,
    string? Family,
    string? Given,
    string? BirthDate,
    string? Gender);

public sealed record ObservationDto(
    string Id,
    string PatientId,
    string? Code,
    string? Display,
    string? Value,
    string? Unit,
    string? ReferenceRange,
    string Status,
    string? Effective,
    string? Flag,
    bool Abnormal);
