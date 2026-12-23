package dev.dyeallpies.labapi.web;

import dev.dyeallpies.labapi.service.ResultService;
import org.springframework.http.ResponseEntity;
import org.springframework.web.bind.annotation.DeleteMapping;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RestController;

@RestController
@RequestMapping("/api/results")
public class ResultController {
    private final ResultService results;

    public ResultController(ResultService results) {
        this.results = results;
    }

    @DeleteMapping("/{id}")
    public ResponseEntity<Void> delete(@PathVariable Long id) {
        results.delete(id);
        return ResponseEntity.noContent().build();
    }
}
