package dev.dyeallpies.labapi.web;

import dev.dyeallpies.labapi.service.PatientService;
import dev.dyeallpies.labapi.service.Requests.PatientRequest;
import dev.dyeallpies.labapi.service.Requests.ResultRequest;
import dev.dyeallpies.labapi.service.ResultService;
import dev.dyeallpies.labapi.service.Views.LatestResultView;
import dev.dyeallpies.labapi.service.Views.PageView;
import dev.dyeallpies.labapi.service.Views.PatientView;
import dev.dyeallpies.labapi.service.Views.ResultView;
import jakarta.validation.Valid;
import jakarta.validation.constraints.Max;
import jakarta.validation.constraints.Min;
import java.net.URI;
import java.util.List;
import org.springframework.http.ResponseEntity;
import org.springframework.web.bind.annotation.DeleteMapping;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.PutMapping;
import org.springframework.web.bind.annotation.RequestBody;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.bind.annotation.RestController;

@RestController
@RequestMapping("/api/patients")
public class PatientController {
    private final PatientService patients;
    private final ResultService results;

    public PatientController(PatientService patients, ResultService results) {
        this.patients = patients;
        this.results = results;
    }

    @GetMapping
    public List<PatientView> list() {
        return patients.list();
    }

    @GetMapping("/{id}")
    public PatientView get(@PathVariable Long id) {
        return patients.get(id);
    }

    @PostMapping
    public ResponseEntity<PatientView> create(@Valid @RequestBody PatientRequest request) {
        PatientView created = patients.create(request);
        return ResponseEntity.created(URI.create("/api/patients/" + created.id())).body(created);
    }

    @PutMapping("/{id}")
    public PatientView update(@PathVariable Long id, @Valid @RequestBody PatientRequest request) {
        return patients.update(id, request);
    }

    @DeleteMapping("/{id}")
    public ResponseEntity<Void> delete(@PathVariable Long id) {
        patients.delete(id);
        return ResponseEntity.noContent().build();
    }

    @PostMapping("/{id}/results")
    public ResponseEntity<ResultView> addResult(@PathVariable Long id, @Valid @RequestBody ResultRequest request) {
        ResultView created = results.add(id, request);
        return ResponseEntity.created(URI.create("/api/results/" + created.id())).body(created);
    }

    @GetMapping("/{id}/results")
    public PageView<ResultView> history(@PathVariable Long id,
                                        @RequestParam(required = false) String loinc,
                                        @RequestParam(defaultValue = "0") @Min(0) int page,
                                        @RequestParam(defaultValue = "20") @Min(1) @Max(100) int size) {
        return results.history(id, loinc, page, size);
    }

    @GetMapping("/{id}/latest")
    public List<LatestResultView> latest(@PathVariable Long id) {
        return results.latest(id);
    }
}
