package dev.dyeallpies.labapi.repo;

import dev.dyeallpies.labapi.domain.Analyte;
import java.time.Instant;
import java.math.BigDecimal;
import java.util.List;
import java.util.Optional;
import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.Query;
import org.springframework.data.repository.query.Param;

public interface AnalyteRepository extends JpaRepository<Analyte, Long> {
    boolean existsByLoincCode(String loincCode);

    Optional<Analyte> findByLoincCode(String loincCode);

    interface AbnormalRateRow {
        String getLoinc();
        String getName();
        long getResults();
        long getAbnormal();
        BigDecimal getRate();
    }

    /** Per analyte: results and abnormal results in the window, and their ratio to 4 decimals. */
    @Query(nativeQuery = true, value = ""
            + "SELECT a.loinc_code AS loinc, a.name AS name, count(*) AS results, "
            + "count(*) FILTER (WHERE r.flag <> 'N') AS abnormal, "
            + "round(CAST(count(*) FILTER (WHERE r.flag <> 'N') AS numeric) / count(*), 4) AS rate "
            + "FROM lab_result r JOIN analyte a ON a.id = r.analyte_id "
            + "WHERE r.observed_at >= :fromTs AND r.observed_at < :toTs "
            + "GROUP BY a.id, a.loinc_code, a.name "
            + "HAVING count(*) >= :minResults "
            + "ORDER BY rate DESC, a.loinc_code")
    List<AbnormalRateRow> abnormalRates(@Param("fromTs") Instant from, @Param("toTs") Instant to,
                                        @Param("minResults") long minResults);
}
