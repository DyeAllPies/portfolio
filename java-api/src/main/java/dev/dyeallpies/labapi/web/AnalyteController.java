package dev.dyeallpies.labapi.web;

import dev.dyeallpies.labapi.service.AnalyteService;
import dev.dyeallpies.labapi.service.BadRequestException;
import dev.dyeallpies.labapi.service.Requests.AnalyteRequest;
import dev.dyeallpies.labapi.service.Views.AbnormalRateView;
import dev.dyeallpies.labapi.service.Views.AnalyteView;
import jakarta.validation.Valid;
import jakarta.validation.constraints.Min;
import java.net.URI;
import java.time.Instant;
import java.util.List;
import org.springframework.http.ResponseEntity;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestBody;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.bind.annotation.RestController;

@RestController
@RequestMapping("/api/analytes")
public class AnalyteController {
    private final AnalyteService analytes;

    public AnalyteController(AnalyteService analytes) {
        this.analytes = analytes;
    }

    @GetMapping
    public List<AnalyteView> list() {
        return analytes.list();
    }

    @GetMapping("/{id}")
    public AnalyteView get(@PathVariable Long id) {
        return analytes.get(id);
    }

    @PostMapping
    public ResponseEntity<AnalyteView> create(@Valid @RequestBody AnalyteRequest request) {
        AnalyteView created = analytes.create(request);
        return ResponseEntity.created(URI.create("/api/analytes/" + created.id())).body(created);
    }

    @GetMapping("/abnormal-rates")
    public List<AbnormalRateView> abnormalRates(@RequestParam Instant from, @RequestParam Instant to,
                                                @RequestParam(defaultValue = "1") @Min(1) long minResults) {
        if (!from.isBefore(to)) {
            throw new BadRequestException("from must be before to");
        }
        return analytes.abnormalRates(from, to, minResults);
    }
}
