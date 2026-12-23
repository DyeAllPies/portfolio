package dev.dyeallpies.labapi.service;

import dev.dyeallpies.labapi.domain.Analyte;
import dev.dyeallpies.labapi.repo.AnalyteRepository;
import dev.dyeallpies.labapi.service.Requests.AnalyteRequest;
import dev.dyeallpies.labapi.service.Views.AbnormalRateView;
import dev.dyeallpies.labapi.service.Views.AnalyteView;
import java.time.Instant;
import java.util.List;
import org.springframework.data.domain.Sort;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

@Service
@Transactional(readOnly = true)
public class AnalyteService {
    private final AnalyteRepository analytes;

    public AnalyteService(AnalyteRepository analytes) {
        this.analytes = analytes;
    }

    public List<AnalyteView> list() {
        return analytes.findAll(Sort.by("id")).stream().map(AnalyteService::view).toList();
    }

    public AnalyteView get(Long id) {
        return analytes.findById(id).map(AnalyteService::view)
                .orElseThrow(() -> new NotFoundException("analyte " + id + " not found"));
    }

    @Transactional
    public AnalyteView create(AnalyteRequest request) {
        if (analytes.existsByLoincCode(request.loinc())) {
            throw new ConflictException("an analyte with loinc " + request.loinc() + " already exists");
        }
        return view(analytes.save(new Analyte(request.loinc(), request.name(), request.unit(), request.refLow(),
                request.refHigh())));
    }

    public List<AbnormalRateView> abnormalRates(Instant from, Instant to, long minResults) {
        return analytes.abnormalRates(from, to, minResults).stream()
                .map(r -> new AbnormalRateView(r.getLoinc(), r.getName(), r.getResults(), r.getAbnormal(),
                        r.getRate()))
                .toList();
    }

    private static AnalyteView view(Analyte a) {
        return new AnalyteView(a.getId(), a.getLoincCode(), a.getName(), a.getUnit(), a.getRefLow(), a.getRefHigh());
    }
}
