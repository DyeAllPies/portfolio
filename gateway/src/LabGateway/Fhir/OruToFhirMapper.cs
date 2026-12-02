using System.Globalization;
using System.Text.RegularExpressions;
using Hl7.Fhir.Model;
using LabGateway.Hl7;

namespace LabGateway.Fhir;

/// <summary>
/// Maps a validated HL7 v2 ORU^R01 to a FHIR R4 collection Bundle: one
/// Patient (PID), one Specimen per SPM (or one per OBR when the message has
/// no SPM) and one Observation per OBX. The mapping follows the HL7 v2-to-FHIR
/// IG's ORU segment maps where it covers a field; ids are derived from the
/// message, so posting the same message twice yields the same resources.
/// </summary>
public sealed partial class OruToFhirMapper(TimeSpan defaultOffset)
{
    /// <summary>Base for entry fullUrls; a reserved example domain until a real host exists.</summary>
    public const string BaseUrl = "https://lab-gateway.example.org/fhir/";
    public const string Loinc = "http://loinc.org";
    public const string Ucum = "http://unitsofmeasure.org";
    public const string Interpretation = "http://terminology.hl7.org/CodeSystem/v3-ObservationInterpretation";
    public const string ObservationCategory = "http://terminology.hl7.org/CodeSystem/observation-category";
    public const string SpecimenType = "http://terminology.hl7.org/CodeSystem/v2-0487";

    public OruToFhirMapper() : this(TimeSpan.Zero) { }

    public Bundle Map(Hl7Message msg)
    {
        var controlId = SafeId(msg.Msh.Get(10));
        var pid = msg.First("PID") ?? throw new InvalidOperationException("PID missing; validate first.");
        var patient = MapPatient(pid);

        var bundle = new Bundle
        {
            Type = Bundle.BundleType.Collection,
            Identifier = new Identifier("urn:hl7v2:msh-10", msg.Msh.Get(10)),
            Timestamp = ParseTs(msg.Msh.Get(7)) is { } ts ? DateTimeOffset.Parse(ts, CultureInfo.InvariantCulture) : null,
        };
        Add(bundle, patient);

        Specimen? current = null;
        var obrIndex = 0;
        var obrTime = (string?)null;
        var obxIndex = 0;
        foreach (var seg in msg.Segments)
        {
            switch (seg.Id)
            {
                case "OBR":
                    obrIndex++;
                    obxIndex = 0;
                    obrTime = ParseTs(seg.Get(7));
                    // Specimen from OBR until an SPM in this order replaces it.
                    current = new Specimen
                    {
                        Id = $"{controlId}-spm{obrIndex}",
                        Subject = Ref(patient),
                        Collection = obrTime is null ? null : new Specimen.CollectionComponent { Collected = new FhirDateTime(obrTime) },
                    };
                    var src = seg.Get(15);
                    if (src.Length > 0)
                        current.Type = new CodeableConcept(SpecimenType, src);
                    Add(bundle, current);
                    break;

                case "SPM" when current is not null:
                    if (seg.Get(2).Length > 0)
                        current.AccessionIdentifier = new Identifier("urn:hl7v2:spm-2", seg.Get(2));
                    if (seg.Get(4).Length > 0)
                        current.Type = Coded(seg, 4, SpecimenType);
                    if (ParseTs(seg.Get(17)) is { } collected)
                        current.Collection = new Specimen.CollectionComponent { Collected = new FhirDateTime(collected) };
                    break;

                case "OBX":
                    obxIndex++;
                    Add(bundle, MapObservation(seg, controlId, obrIndex, obxIndex, patient, current, obrTime));
                    break;
            }
        }
        return bundle;
    }

    internal static Patient MapPatient(Hl7Segment pid)
    {
        var mrn = pid.Get(3, 1);
        var authority = pid.Get(3, 4);
        var patient = new Patient
        {
            Id = PatientId(authority, mrn),
            Identifier = [new Identifier(authority.Length > 0 ? $"urn:id:{authority}" : "urn:id:local", mrn)],
        };
        if (pid.Get(5, 1).Length > 0)
        {
            var name = new HumanName { Family = pid.Get(5, 1) };
            if (pid.Get(5, 2).Length > 0) name.Given = [pid.Get(5, 2)];
            patient.Name = [name];
        }
        var dob = pid.Get(7);
        if (dob.Length >= 8)
            patient.BirthDate = $"{dob[..4]}-{dob[4..6]}-{dob[6..8]}";
        patient.Gender = pid.Get(8) switch
        {
            "M" => AdministrativeGender.Male,
            "F" => AdministrativeGender.Female,
            "O" or "A" => AdministrativeGender.Other,
            "U" => AdministrativeGender.Unknown,
            _ => null,
        };
        return patient;
    }

    private Observation MapObservation(Hl7Segment obx, string controlId, int obrIndex, int obxIndex, Patient patient,
        Specimen? specimen, string? obrTime)
    {
        var setId = obx.Get(1) is { Length: > 0 } s ? s : obxIndex.ToString(CultureInfo.InvariantCulture);
        var obs = new Observation
        {
            Id = $"{controlId}-{obrIndex}-{SafeId(setId)}",
            Status = obx.Get(11) switch
            {
                "F" => ObservationStatus.Final,
                "C" => ObservationStatus.Corrected,
                "P" or "R" or "I" => ObservationStatus.Preliminary,
                "X" => ObservationStatus.Cancelled,
                "W" or "D" => ObservationStatus.EnteredInError,
                _ => ObservationStatus.Unknown,
            },
            Category = [new CodeableConcept(ObservationCategory, "laboratory", "Laboratory")],
            Code = Coded(obx, 3, Loinc),
            Subject = Ref(patient),
            Specimen = specimen is null ? null : Ref(specimen),
        };

        if ((ParseTs(obx.Get(14)) ?? obrTime) is { } effective)
            obs.Effective = new FhirDateTime(effective);

        var raw = obx.Get(5);
        if (raw.Length > 0)
        {
            obs.Value = obx.Get(2) switch
            {
                "NM" => Quantity(decimal.Parse(raw, NumberStyles.Float, CultureInfo.InvariantCulture), obx),
                "CE" or "CWE" => Coded(obx, 5, Loinc),
                _ => new FhirString(raw),
            };
        }

        if (ParseRange(obx.Get(7), obx) is { } range)
            obs.ReferenceRange = [range];

        var flag = obx.Get(8);
        if (flag.Length > 0)
            obs.Interpretation = [new CodeableConcept(Interpretation, flag, InterpretationText(flag))];

        return obs;
    }

    private static Quantity Quantity(decimal value, Hl7Segment obx)
    {
        var unit = obx.Get(6, 1);
        var q = new Quantity { Value = value };
        if (unit.Length > 0)
        {
            q.Unit = obx.Get(6, 2) is { Length: > 0 } text ? text : unit;
            q.System = Ucum;
            q.Code = unit;
        }
        return q;
    }

    private static Observation.ReferenceRangeComponent? ParseRange(string text, Hl7Segment obx)
    {
        if (text.Length == 0) return null;
        var range = new Observation.ReferenceRangeComponent { Text = text };
        var m = RangeRegex().Match(text);
        if (m.Success)
        {
            range.Low = Quantity(decimal.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), obx);
            range.High = Quantity(decimal.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), obx);
        }
        else if (text.StartsWith('<') && decimal.TryParse(text[1..], NumberStyles.Float, CultureInfo.InvariantCulture, out var hi))
            range.High = Quantity(hi, obx);
        else if (text.StartsWith('>') && decimal.TryParse(text[1..], NumberStyles.Float, CultureInfo.InvariantCulture, out var lo))
            range.Low = Quantity(lo, obx);
        return range;
    }

    private static string InterpretationText(string flag) => flag switch
    {
        "H" => "High",
        "L" => "Low",
        "HH" => "Critical high",
        "LL" => "Critical low",
        "N" => "Normal",
        "A" => "Abnormal",
        "AA" => "Critical abnormal",
        _ => flag,
    };

    internal static string PatientId(string authority, string mrn) =>
        "pat-" + SafeId(authority.Length > 0 ? $"{authority}-{mrn}" : mrn);

    /// <summary>CE/CWE field: code^text^coding system. "LN" is LOINC.</summary>
    internal static CodeableConcept Coded(Hl7Segment seg, int field, string defaultSystem)
    {
        var system = seg.Get(field, 3) switch
        {
            "LN" => Loinc,
            "UCUM" => Ucum,
            "HL70487" => SpecimenType,
            "" => defaultSystem,
            var other => $"urn:hl7v2:codesystem:{other}",
        };
        var text = seg.Get(field, 2);
        return new CodeableConcept(system, seg.Get(field, 1), text.Length > 0 ? text : null, text.Length > 0 ? text : null);
    }

    /// <summary>HL7 TS (YYYY[MM[DD[HH[MM[SS]]]]][+/-ZZZZ]) to a FHIR dateTime string.</summary>
    public string? ParseTs(string ts)
    {
        if (ts.Length < 4) return null;
        var m = TsRegex().Match(ts);
        if (!m.Success) return null;
        var g = m.Groups;
        var date = g[1].Value;
        if (g[2].Success) date += "-" + g[2].Value;
        if (g[3].Success) date += "-" + g[3].Value;
        if (!g[4].Success) return date;
        var time = $"{date}T{g[4].Value}:{(g[5].Success ? g[5].Value : "00")}:{(g[6].Success ? g[6].Value : "00")}";
        string zone;
        if (g[7].Success)
            zone = $"{g[7].Value[..3]}:{g[7].Value[3..]}";
        else
            zone = defaultOffset == TimeSpan.Zero ? "Z" : (defaultOffset < TimeSpan.Zero ? "-" : "+") + defaultOffset.ToString(@"hh\:mm");
        return time + zone;
    }

    private static void Add(Bundle bundle, Resource resource) =>
        bundle.Entry.Add(new Bundle.EntryComponent
        {
            FullUrl = $"{BaseUrl}{resource.TypeName}/{resource.Id}",
            Resource = resource,
        });

    private static ResourceReference Ref(Resource r) => new($"{r.TypeName}/{r.Id}");

    internal static string SafeId(string s)
    {
        var id = IdRegex().Replace(s, "-").Trim('-');
        if (id.Length == 0) id = "x";
        return id.Length > 48 ? id[..48] : id;
    }

    [GeneratedRegex(@"[^A-Za-z0-9\-\.]+")] private static partial Regex IdRegex();
    [GeneratedRegex(@"^\s*(-?\d+(?:\.\d+)?)\s*-\s*(-?\d+(?:\.\d+)?)\s*$")] private static partial Regex RangeRegex();
    [GeneratedRegex(@"^(\d{4})(\d{2})?(\d{2})?(\d{2})?(\d{2})?(\d{2})?(?:\.\d+)?([+-]\d{4})?$")] private static partial Regex TsRegex();
}
