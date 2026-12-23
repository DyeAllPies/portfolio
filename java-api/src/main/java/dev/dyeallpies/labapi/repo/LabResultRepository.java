package dev.dyeallpies.labapi.repo;

import dev.dyeallpies.labapi.domain.LabResult;
import java.math.BigDecimal;
import java.time.Instant;
import java.util.List;
import org.springframework.data.domain.Page;
import org.springframework.data.domain.Pageable;
import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.Query;
import org.springframework.data.repository.query.Param;

public interface LabResultRepository extends JpaRepository<LabResult, Long> {
    boolean existsByPatientId(Long patientId);

    @Query(value = "SELECT r FROM LabResult r JOIN FETCH r.analyte a WHERE r.patient.id = :patientId "
            + "ORDER BY r.observedAt DESC, r.id DESC",
            countQuery = "SELECT count(r) FROM LabResult r WHERE r.patient.id = :patientId")
    Page<LabResult> history(@Param("patientId") Long patientId, Pageable pageable);

    @Query(value = "SELECT r FROM LabResult r JOIN FETCH r.analyte a WHERE r.patient.id = :patientId "
            + "AND a.loincCode = :loinc ORDER BY r.observedAt DESC, r.id DESC",
            countQuery = "SELECT count(r) FROM LabResult r WHERE r.patient.id = :patientId "
                    + "AND r.analyte.loincCode = :loinc")
    Page<LabResult> historyOfAnalyte(@Param("patientId") Long patientId, @Param("loinc") String loinc,
                                     Pageable pageable);

    interface LatestRow {
        Long getId();
        String getLoinc();
        String getAnalyte();
        BigDecimal getValue();
        String getUnit();
        String getFlag();
        Instant getObserved();
    }

    /** The newest result of each analyte the patient has: DISTINCT ON keeps the first row of each analyte_id. */
    @Query(nativeQuery = true, value = ""
            + "SELECT DISTINCT ON (analyte_id) r.id AS id, a.loinc_code AS loinc, a.name AS analyte, "
            + "r.value AS value, a.unit AS unit, r.flag AS flag, r.observed_at AS observed "
            + "FROM lab_result r JOIN analyte a ON a.id = r.analyte_id "
            + "WHERE r.patient_id = :patientId "
            + "ORDER BY analyte_id, observed_at DESC")
    List<LatestRow> latestPerAnalyte(@Param("patientId") Long patientId);
}
