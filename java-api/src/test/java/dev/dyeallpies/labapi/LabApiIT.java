package dev.dyeallpies.labapi;

import static org.assertj.core.api.Assertions.assertThat;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.delete;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.put;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.header;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

import com.fasterxml.jackson.core.type.TypeReference;
import com.fasterxml.jackson.databind.ObjectMapper;
import dev.dyeallpies.labapi.domain.FlagClassifier;
import java.math.BigDecimal;
import java.util.List;
import java.util.Map;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeAll;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Tag;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.web.servlet.AutoConfigureMockMvc;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.http.MediaType;
import org.springframework.jdbc.core.JdbcTemplate;
import org.springframework.test.context.DynamicPropertyRegistry;
import org.springframework.test.context.DynamicPropertySource;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.test.web.servlet.ResultActions;
import org.springframework.test.web.servlet.request.MockHttpServletRequestBuilder;

/**
 * Runs the whole application over a real PostgreSQL. The seed (V2__sample_data.sql) is read, never wiped: the
 * tests create only patients whose mrn starts with ITMRN- and the analyte 99001-1, and delete only those. Their
 * results are dated 2030, outside the window the seed assertions use.
 */
@Tag("integration")
@SpringBootTest
@AutoConfigureMockMvc
class LabApiIT {
    private static final String WINDOW = "from=2026-01-01T00:00:00Z&to=2027-01-01T00:00:00Z";
    private static final String SEED_PATIENT = "SYNTHMRN-SYN000123";

    @BeforeAll
    static void database() {
        TestDatabase.require();
    }

    @DynamicPropertySource
    static void datasource(DynamicPropertyRegistry registry) {
        registry.add("spring.datasource.url", TestDatabase::url);
        registry.add("spring.datasource.username", TestDatabase::user);
        registry.add("spring.datasource.password", TestDatabase::password);
    }

    @Autowired
    MockMvc mvc;
    @Autowired
    JdbcTemplate jdbc;
    @Autowired
    ObjectMapper json;

    @BeforeEach
    @AfterEach
    void removeTestRows() {
        jdbc.update("DELETE FROM lab_result WHERE patient_id IN (SELECT id FROM patient WHERE mrn LIKE 'ITMRN-%')");
        jdbc.update("DELETE FROM lab_result WHERE analyte_id IN (SELECT id FROM analyte WHERE loinc_code = '99001-1')");
        jdbc.update("DELETE FROM patient WHERE mrn LIKE 'ITMRN-%'");
        jdbc.update("DELETE FROM analyte WHERE loinc_code = '99001-1'");
    }

    // ---- helpers

    private String body(ResultActions actions) throws Exception {
        return actions.andReturn().getResponse().getContentAsString();
    }

    private Map<String, Object> map(String text) throws Exception {
        return json.readValue(text, new TypeReference<>() { });
    }

    private List<Map<String, Object>> list(String text) throws Exception {
        return json.readValue(text, new TypeReference<>() { });
    }

    private ResultActions send(MockHttpServletRequestBuilder request, String content) throws Exception {
        return mvc.perform(request.contentType(MediaType.APPLICATION_JSON).content(content));
    }

    private static String patientJson(String mrn, String family) {
        return "{\"mrn\":\"" + mrn + "\",\"familyName\":\"" + family + "\",\"givenName\":\"IT\","
                + "\"birthDate\":\"1990-05-05\"}";
    }

    private long idOf(String text) throws Exception {
        return ((Number) map(text).get("id")).longValue();
    }

    private long createPatient(String mrn) throws Exception {
        return idOf(body(send(post("/api/patients"), patientJson(mrn, "TESTPATIENT")).andExpect(status().isCreated())));
    }

    private ResultActions addResult(long patientId, String loinc, String value) throws Exception {
        return send(post("/api/patients/" + patientId + "/results"),
                "{\"loinc\":\"" + loinc + "\",\"value\":" + value + ",\"observedAt\":\"2030-03-01T10:00:00Z\"}");
    }

    private long seedPatientId() {
        return jdbc.queryForObject("SELECT id FROM patient WHERE mrn = ?", Long.class, SEED_PATIENT);
    }

    @SuppressWarnings("unchecked")
    private static List<Map<String, Object>> items(Map<String, Object> page) {
        return (List<Map<String, Object>>) page.get("items");
    }

    // ---- cases

    @Test
    void flywayMigratesAndSeedLoads() {
        // SELECT count(*) FROM patient WHERE mrn LIKE 'SYNTHMRN-%'  -> 5 patients in V2
        assertThat(jdbc.queryForObject("SELECT count(*) FROM patient WHERE mrn LIKE 'SYNTHMRN-%'", Long.class))
                .isEqualTo(5L);
        // SELECT count(*) FROM analyte WHERE loinc_code IN ('718-7','777-3','2345-7','6690-2')  -> 4 analytes
        assertThat(jdbc.queryForObject(
                "SELECT count(*) FROM analyte WHERE loinc_code IN ('718-7','777-3','2345-7','6690-2')", Long.class))
                .isEqualTo(4L);
        // SELECT count(*) FROM lab_result r JOIN patient p ON p.id = r.patient_id WHERE p.mrn LIKE 'SYNTHMRN-%'
        // -> 12 + 10 + 10 + 8 = 40 results
        assertThat(jdbc.queryForObject("SELECT count(*) FROM lab_result r JOIN patient p ON p.id = r.patient_id "
                + "WHERE p.mrn LIKE 'SYNTHMRN-%'", Long.class)).isEqualTo(40L);
        assertThat(jdbc.queryForList("SELECT version FROM flyway_schema_history WHERE success ORDER BY installed_rank",
                String.class)).containsExactly("1", "2");
    }

    @Test
    void bothIndexesExist() {
        List<String> defs = jdbc.queryForList(
                "SELECT indexdef FROM pg_indexes WHERE tablename = 'lab_result' ORDER BY indexname", String.class);
        assertThat(defs).anyMatch(d -> d.contains("idx_lab_result_analyte_flag") && d.contains("(analyte_id, flag)"));
        assertThat(defs).anyMatch(d -> d.contains("idx_lab_result_patient_analyte_observed")
                && d.contains("(patient_id, analyte_id, observed_at DESC)"));
    }

    @Test
    void patientCreateReadUpdateDelete() throws Exception {
        long id = createPatient("ITMRN-CRUD1");

        Map<String, Object> read = map(body(mvc.perform(get("/api/patients/" + id)).andExpect(status().isOk())));
        assertThat(read).containsEntry("mrn", "ITMRN-CRUD1").containsEntry("familyName", "TESTPATIENT");

        send(put("/api/patients/" + id), patientJson("ITMRN-CRUD1", "RENAMED")).andExpect(status().isOk());
        assertThat(map(body(mvc.perform(get("/api/patients/" + id)))).get("familyName")).isEqualTo("RENAMED");

        mvc.perform(delete("/api/patients/" + id)).andExpect(status().isNoContent());
        mvc.perform(get("/api/patients/" + id)).andExpect(status().isNotFound());
    }

    @Test
    void duplicateMrnIsConflict() throws Exception {
        createPatient("ITMRN-DUP1");
        send(post("/api/patients"), patientJson("ITMRN-DUP1", "OTHER"))
                .andExpect(status().isConflict())
                .andExpect(header().string("Content-Type", "application/problem+json"));
    }

    @Test
    void deletingAPatientWithResultsIsConflict() throws Exception {
        long patient = createPatient("ITMRN-DEL1");
        long result = idOf(body(addResult(patient, "718-7", "13.0").andExpect(status().isCreated())));

        mvc.perform(delete("/api/patients/" + patient)).andExpect(status().isConflict());
        mvc.perform(delete("/api/results/" + result)).andExpect(status().isNoContent());
        mvc.perform(delete("/api/patients/" + patient)).andExpect(status().isNoContent());
    }

    @Test
    void deletingAResultTwiceIsNotFoundTheSecondTime() throws Exception {
        long patient = createPatient("ITMRN-RES1");
        long result = idOf(body(addResult(patient, "718-7", "13.0")));

        mvc.perform(delete("/api/results/" + result)).andExpect(status().isNoContent());
        mvc.perform(delete("/api/results/" + result)).andExpect(status().isNotFound());
    }

    @Test
    void analyteCreateReadAndDuplicateLoincIsConflict() throws Exception {
        String analyte = "{\"loinc\":\"99001-1\",\"name\":\"Synthetic test analyte\",\"unit\":\"U/L\","
                + "\"refLow\":1,\"refHigh\":2}";
        long id = idOf(body(send(post("/api/analytes"), analyte).andExpect(status().isCreated())));
        assertThat(map(body(mvc.perform(get("/api/analytes/" + id)).andExpect(status().isOk()))))
                .containsEntry("loinc", "99001-1");
        send(post("/api/analytes"), analyte).andExpect(status().isConflict());
    }

    @Test
    void abnormalRatesOverTheSeedWindow() throws Exception {
        // SELECT a.loinc_code, count(*) AS results, count(*) FILTER (WHERE r.flag <> 'N') AS abnormal,
        //        round(count(*) FILTER (WHERE r.flag <> 'N')::numeric / count(*), 4) AS rate
        // FROM lab_result r JOIN analyte a ON a.id = r.analyte_id
        // WHERE r.observed_at >= '2026-01-01Z' AND r.observed_at < '2027-01-01Z'
        // GROUP BY a.loinc_code ORDER BY rate DESC, a.loinc_code
        //   718-7 12 6 0.5 | 2345-7 10 4 0.4 | 777-3 10 4 0.4 | 6690-2 8 2 0.25
        List<Map<String, Object>> all = list(body(mvc.perform(
                get("/api/analytes/abnormal-rates?" + WINDOW + "&minResults=1")).andExpect(status().isOk())));
        assertThat(all).extracting(r -> r.get("loinc")).containsExactly("718-7", "2345-7", "777-3", "6690-2");
        assertThat(all).extracting(r -> ((Number) r.get("results")).longValue()).containsExactly(12L, 10L, 10L, 8L);
        assertThat(all).extracting(r -> ((Number) r.get("abnormal")).longValue()).containsExactly(6L, 4L, 4L, 2L);
        assertThat(all).extracting(r -> ((Number) r.get("rate")).doubleValue()).containsExactly(0.5, 0.4, 0.4, 0.25);

        // The same query with HAVING count(*) >= 10 drops 6690-2 (8 results) and keeps 777-3 and 2345-7, which
        // have exactly 10: the bound is inclusive.
        List<Map<String, Object>> atLeastTen = list(body(mvc.perform(
                get("/api/analytes/abnormal-rates?" + WINDOW + "&minResults=10")).andExpect(status().isOk())));
        assertThat(atLeastTen).extracting(r -> r.get("loinc")).containsExactly("718-7", "2345-7", "777-3");
    }

    @Test
    void latestResultIsTheNewestOfEachAnalyte() throws Exception {
        // SELECT DISTINCT ON (analyte_id) a.loinc_code, r.value, r.flag FROM lab_result r JOIN analyte a ...
        // WHERE patient_id = <SYNTHMRN-SYN000123> ORDER BY analyte_id, observed_at DESC
        //   718-7 10.9 L (also 11.8 on 2026-09-15, 13.2 on 2026-06-10) | 777-3 452 H (also 310)
        //   | 2345-7 98 N (also 105) | 6690-2 7.2 N (also 6.8)
        List<Map<String, Object>> latest = list(body(mvc.perform(get("/api/patients/" + seedPatientId() + "/latest"))
                .andExpect(status().isOk())));
        assertThat(latest).extracting(r -> r.get("loinc")).containsExactly("718-7", "777-3", "2345-7", "6690-2");
        assertThat(latest).extracting(r -> ((Number) r.get("value")).doubleValue())
                .containsExactly(10.9, 452.0, 98.0, 7.2);
        assertThat(latest).extracting(r -> r.get("flag")).containsExactly("L", "H", "N", "N");
    }

    @Test
    void historyIsPagedNewestFirst() throws Exception {
        long id = seedPatientId();
        // SELECT count(*) FROM lab_result WHERE patient_id = <SYNTHMRN-SYN000123>  -> 3 + 2 + 2 + 2 = 9
        // newest: four results at 2026-11-30 12:00Z; oldest: glucose 105 at 2026-06-09. Size 4 -> pages of 4, 4, 1.
        Map<String, Object> first = map(body(mvc.perform(get("/api/patients/" + id + "/results?page=0&size=4"))
                .andExpect(status().isOk())));
        assertThat(first).containsEntry("totalElements", 9).containsEntry("totalPages", 3);
        List<Map<String, Object>> firstItems = items(first);
        assertThat(firstItems).hasSize(4);
        assertThat(firstItems).allMatch(r -> "2026-11-30T12:00:00Z".equals(r.get("observedAt")));

        Map<String, Object> last = map(body(mvc.perform(get("/api/patients/" + id + "/results?page=2&size=4"))
                .andExpect(status().isOk())));
        List<Map<String, Object>> lastItems = items(last);
        assertThat(lastItems).hasSize(1);
        assertThat(lastItems.get(0)).containsEntry("loinc", "2345-7").containsEntry("observedAt", "2026-06-09T12:00:00Z");
        assertThat(((Number) lastItems.get(0).get("value")).doubleValue()).isEqualTo(105.0);
    }

    @Test
    void historyFiltersByLoinc() throws Exception {
        // SELECT value FROM lab_result r JOIN analyte a ... WHERE patient_id = <SYNTHMRN-SYN000123>
        // AND loinc_code = '718-7' ORDER BY observed_at DESC  -> 10.9, 11.8, 13.2
        Map<String, Object> page = map(body(mvc.perform(
                get("/api/patients/" + seedPatientId() + "/results?loinc=718-7")).andExpect(status().isOk())));
        assertThat(page).containsEntry("totalElements", 3);
        assertThat(items(page)).extracting(r -> r.get("loinc")).containsOnly("718-7");
        assertThat(items(page)).extracting(r -> ((Number) r.get("value")).doubleValue())
                .containsExactly(10.9, 11.8, 13.2);
    }

    @Test
    void storedFlagEqualsTheComputedOne() throws Exception {
        long patient = createPatient("ITMRN-FLAG1");
        // 718-7 reference range is 12.0 to 15.5: below, on each bound, above.
        String[] values = {"11.99", "12.0", "15.5", "15.6"};
        String[] expected = {"L", "N", "N", "H"};
        for (int i = 0; i < values.length; i++) {
            Map<String, Object> created = map(body(addResult(patient, "718-7", values[i]).andExpect(status().isCreated())));
            assertThat(created.get("flag")).isEqualTo(expected[i]);
            assertThat(jdbc.queryForObject("SELECT flag FROM lab_result WHERE id = ?", String.class,
                    ((Number) created.get("id")).longValue())).isEqualTo(expected[i]);
        }

        // Every stored row, seed and test rows alike, carries the flag the classifier gives its analyte's range.
        List<Map<String, Object>> rows = jdbc.queryForList(
                "SELECT r.value, r.flag, a.ref_low, a.ref_high FROM lab_result r JOIN analyte a ON a.id = r.analyte_id");
        assertThat(rows).hasSizeGreaterThanOrEqualTo(44);
        for (Map<String, Object> row : rows) {
            assertThat(row.get("flag")).isEqualTo(FlagClassifier.classify((BigDecimal) row.get("value"),
                    (BigDecimal) row.get("ref_low"), (BigDecimal) row.get("ref_high")));
        }
    }
}
