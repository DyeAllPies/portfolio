package dev.dyeallpies.labapi.service;

import java.math.BigDecimal;
import java.time.Instant;
import java.time.LocalDate;
import java.util.List;

/** Response shapes. */
public final class Views {
    private Views() {
    }

    public record PatientView(Long id, String mrn, String familyName, String givenName, LocalDate birthDate) {
    }

    public record AnalyteView(Long id, String loinc, String name, String unit, BigDecimal refLow, BigDecimal refHigh) {
    }

    public record ResultView(Long id, Long patientId, String loinc, String analyte, BigDecimal value, String unit,
                             String flag, Instant observedAt) {
    }

    public record LatestResultView(Long id, String loinc, String analyte, BigDecimal value, String unit, String flag,
                                   Instant observedAt) {
    }

    public record AbnormalRateView(String loinc, String name, long results, long abnormal, BigDecimal rate) {
    }

    public record PageView<T>(List<T> items, int page, int size, long totalElements, int totalPages) {
    }
}
