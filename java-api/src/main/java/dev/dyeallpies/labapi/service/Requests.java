package dev.dyeallpies.labapi.service;

import jakarta.validation.constraints.NotBlank;
import jakarta.validation.constraints.NotNull;
import jakarta.validation.constraints.Past;
import jakarta.validation.constraints.Pattern;
import jakarta.validation.constraints.Size;
import java.math.BigDecimal;
import java.time.Instant;
import java.time.LocalDate;

/** Request bodies with their Bean Validation rules. */
public final class Requests {
    private Requests() {
    }

    public record PatientRequest(
            @NotNull
            @Pattern(regexp = "[A-Z0-9-]{4,32}", message = "must match [A-Z0-9-]{4,32}")
            String mrn,
            @NotBlank @Size(max = 100) String familyName,
            @NotBlank @Size(max = 100) String givenName,
            @NotNull @Past LocalDate birthDate) {
    }

    public record AnalyteRequest(
            @NotNull @Pattern(regexp = "[0-9]{1,7}-[0-9]", message = "must look like 718-7") String loinc,
            @NotBlank @Size(max = 200) String name,
            @Size(max = 32) String unit,
            BigDecimal refLow,
            BigDecimal refHigh) {
    }

    public record ResultRequest(
            @NotBlank String loinc,
            @NotNull BigDecimal value,
            @NotNull Instant observedAt) {
    }
}
