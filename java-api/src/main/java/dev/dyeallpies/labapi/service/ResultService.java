package dev.dyeallpies.labapi.service;

import dev.dyeallpies.labapi.domain.Analyte;
import dev.dyeallpies.labapi.domain.FlagClassifier;
import dev.dyeallpies.labapi.domain.LabResult;
import dev.dyeallpies.labapi.repo.AnalyteRepository;
import dev.dyeallpies.labapi.repo.LabResultRepository;
import dev.dyeallpies.labapi.repo.PatientRepository;
import dev.dyeallpies.labapi.service.Requests.ResultRequest;
import dev.dyeallpies.labapi.service.Views.LatestResultView;
import dev.dyeallpies.labapi.service.Views.PageView;
import dev.dyeallpies.labapi.service.Views.ResultView;
import java.util.List;
import org.springframework.data.domain.Page;
import org.springframework.data.domain.PageRequest;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

@Service
@Transactional(readOnly = true)
public class ResultService {
    private final PatientRepository patients;
    private final AnalyteRepository analytes;
    private final LabResultRepository results;

    public ResultService(PatientRepository patients, AnalyteRepository analytes, LabResultRepository results) {
        this.patients = patients;
        this.analytes = analytes;
        this.results = results;
    }

    /** Stores the result with the flag computed from the analyte's reference range. */
    @Transactional
    public ResultView add(Long patientId, ResultRequest request) {
        var patient = patients.findById(patientId)
                .orElseThrow(() -> new NotFoundException("patient " + patientId + " not found"));
        Analyte a = analytes.findByLoincCode(request.loinc())
                .orElseThrow(() -> new NotFoundException("analyte " + request.loinc() + " not found"));
        String flag = FlagClassifier.classify(request.value(), a.getRefLow(), a.getRefHigh());
        return view(results.save(new LabResult(patient, a, request.value(), flag, request.observedAt())));
    }

    public PageView<ResultView> history(Long patientId, String loinc, int page, int size) {
        if (!patients.existsById(patientId)) {
            throw new NotFoundException("patient " + patientId + " not found");
        }
        PageRequest paging = PageRequest.of(page, size);
        Page<LabResult> found = (loinc == null || loinc.isBlank())
                ? results.history(patientId, paging)
                : results.historyOfAnalyte(patientId, loinc, paging);
        return new PageView<>(found.map(ResultService::view).getContent(), found.getNumber(), found.getSize(),
                found.getTotalElements(), found.getTotalPages());
    }

    public List<LatestResultView> latest(Long patientId) {
        if (!patients.existsById(patientId)) {
            throw new NotFoundException("patient " + patientId + " not found");
        }
        return results.latestPerAnalyte(patientId).stream()
                .map(r -> new LatestResultView(r.getId(), r.getLoinc(), r.getAnalyte(), r.getValue(), r.getUnit(),
                        r.getFlag(), r.getObserved()))
                .toList();
    }

    @Transactional
    public void delete(Long id) {
        LabResult r = results.findById(id).orElseThrow(() -> new NotFoundException("result " + id + " not found"));
        results.delete(r);
    }

    private static ResultView view(LabResult r) {
        return new ResultView(r.getId(), r.getPatient().getId(), r.getAnalyte().getLoincCode(),
                r.getAnalyte().getName(), r.getValue(), r.getAnalyte().getUnit(), r.getFlag(), r.getObservedAt());
    }
}
