package dev.dyeallpies.labapi.web;

import static org.mockito.ArgumentMatchers.any;
import static org.mockito.Mockito.when;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.content;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

import dev.dyeallpies.labapi.service.AnalyteService;
import dev.dyeallpies.labapi.service.ConflictException;
import dev.dyeallpies.labapi.service.NotFoundException;
import dev.dyeallpies.labapi.service.PatientService;
import dev.dyeallpies.labapi.service.ResultService;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.web.servlet.WebMvcTest;
import org.springframework.http.MediaType;
import org.springframework.test.context.bean.override.mockito.MockitoBean;
import org.springframework.test.web.servlet.MockMvc;

@WebMvcTest({PatientController.class, AnalyteController.class, ResultController.class})
class ApiErrorsTest {
    @Autowired
    MockMvc mvc;

    @MockitoBean
    PatientService patients;
    @MockitoBean
    AnalyteService analytes;
    @MockitoBean
    ResultService results;

    private static String patientBody(String mrn) {
        return "{\"mrn\":\"" + mrn + "\",\"familyName\":\"TESTPATIENT\",\"givenName\":\"ALPHA\","
                + "\"birthDate\":\"1985-04-12\"}";
    }

    @Test
    void invalidMrnIsBadRequestWithFieldList() throws Exception {
        mvc.perform(post("/api/patients").contentType(MediaType.APPLICATION_JSON).content(patientBody("bad mrn")))
                .andExpect(status().isBadRequest())
                .andExpect(content().contentTypeCompatibleWith(MediaType.APPLICATION_PROBLEM_JSON))
                .andExpect(jsonPath("$.errors.length()").value(1))
                .andExpect(jsonPath("$.errors[0].field").value("mrn"));
    }

    @Test
    void unknownPatientIsNotFound() throws Exception {
        when(patients.get(99L)).thenThrow(new NotFoundException("patient 99 not found"));
        mvc.perform(get("/api/patients/99"))
                .andExpect(status().isNotFound())
                .andExpect(content().contentTypeCompatibleWith(MediaType.APPLICATION_PROBLEM_JSON))
                .andExpect(jsonPath("$.detail").value("patient 99 not found"));
    }

    @Test
    void duplicateMrnIsConflict() throws Exception {
        when(patients.create(any())).thenThrow(new ConflictException("a patient with mrn SYNTH-1 already exists"));
        mvc.perform(post("/api/patients").contentType(MediaType.APPLICATION_JSON).content(patientBody("SYNTH-1")))
                .andExpect(status().isConflict())
                .andExpect(content().contentTypeCompatibleWith(MediaType.APPLICATION_PROBLEM_JSON));
    }

    @Test
    void windowEndingBeforeItStartsIsBadRequest() throws Exception {
        mvc.perform(get("/api/analytes/abnormal-rates")
                        .param("from", "2026-02-01T00:00:00Z").param("to", "2026-01-01T00:00:00Z"))
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.detail").value("from must be before to"));
    }
}
