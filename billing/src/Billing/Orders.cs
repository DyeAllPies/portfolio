namespace Billing.Orders;

public record LabTest(string Loinc, string Name);

public record LabOrder(
    string OrderId,
    string PatientId,
    string CareUnit,
    DateTimeOffset CollectedAt,
    IReadOnlyList<LabTest> Tests);
