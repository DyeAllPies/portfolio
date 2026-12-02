<?php

namespace App\Services;

use Illuminate\Http\Client\ConnectionException;
use Illuminate\Http\Client\PendingRequest;
use Illuminate\Support\Facades\Http;

/**
 * Reads the lab gateway's FHIR R4 API and posts HL7 v2 messages to it.
 * Every method returns plain arrays shaped for the views, so the views
 * never walk FHIR JSON themselves.
 */
class FhirClient
{
    public function __construct(private readonly string $baseUrl)
    {
    }

    private function http(): PendingRequest
    {
        return Http::baseUrl(rtrim($this->baseUrl, '/'))
            ->acceptJson()
            ->timeout(5);
    }

    /** @return list<array{id:string, mrn:string, name:string, birthDate:?string, gender:?string}> */
    public function patients(): array
    {
        return array_map(
            fn (array $p) => $this->patientRow($p),
            $this->search('Patient'),
        );
    }

    public function patient(string $id): ?array
    {
        $res = $this->http()->get("/fhir/Patient/{$id}");
        if ($res->status() === 404) {
            return null;
        }
        $res->throw();

        return $this->patientRow($res->json());
    }

    /** @return list<array<string, mixed>> newest first */
    public function observations(string $patientId): array
    {
        $rows = array_map(fn (array $o) => $this->observationRow($o), $this->search('Observation', ['patient' => $patientId]));
        usort($rows, fn ($a, $b) => strcmp((string) $b['effective'], (string) $a['effective']) ?: strcmp($a['name'], $b['name']));

        return $rows;
    }

    /** @return list<array<string, mixed>> newest first */
    public function imagingStudies(string $patientId): array
    {
        $rows = array_map(fn (array $s) => $this->imagingRow($s), $this->search('ImagingStudy', ['patient' => $patientId]));
        usort($rows, fn ($a, $b) => strcmp((string) $b['started'], (string) $a['started']) ?: strcmp($a['accession'], $b['accession']));

        return $rows;
    }

    /**
     * Posts one ER7 message.
     *
     * @return array{ok:bool, status:int, patientId:?string, issues:list<string>}
     */
    public function postOru(string $er7): array
    {
        $res = $this->http()
            ->withBody($er7, 'x-application/hl7-v2+er7')
            ->post('/hl7/oru');

        $json = $res->json() ?? [];
        if ($res->successful()) {
            $patient = collect($json['entry'] ?? [])->first(fn ($e) => ($e['resource']['resourceType'] ?? null) === 'Patient');

            return ['ok' => true, 'status' => $res->status(), 'patientId' => $patient['resource']['id'] ?? null, 'issues' => []];
        }

        $issues = array_map(
            fn (array $i) => trim(implode(': ', array_filter([implode(', ', $i['expression'] ?? []), $i['diagnostics'] ?? '']))),
            $json['issue'] ?? [],
        );

        return ['ok' => false, 'status' => $res->status(), 'patientId' => null, 'issues' => $issues ?: ["Gateway answered HTTP {$res->status()}."]];
    }

    /** @return list<array<string, mixed>> the resources of a searchset */
    private function search(string $type, array $query = []): array
    {
        $bundle = $this->http()->get("/fhir/{$type}", $query)->throw()->json();

        return array_values(array_map(fn ($e) => $e['resource'], $bundle['entry'] ?? []));
    }

    private function patientRow(array $p): array
    {
        $name = $p['name'][0] ?? [];

        return [
            'id' => $p['id'],
            'mrn' => $p['identifier'][0]['value'] ?? '',
            'name' => trim(($name['family'] ?? '').', '.implode(' ', $name['given'] ?? []), ', '),
            'birthDate' => $p['birthDate'] ?? null,
            'gender' => $p['gender'] ?? null,
        ];
    }

    private function observationRow(array $o): array
    {
        $coding = $o['code']['coding'][0] ?? [];
        $q = $o['valueQuantity'] ?? null;
        $range = $o['referenceRange'][0] ?? null;
        $flag = $o['interpretation'][0]['coding'][0]['code'] ?? null;

        return [
            'id' => $o['id'],
            'loinc' => $coding['code'] ?? '',
            'name' => $coding['display'] ?? ($o['code']['text'] ?? ''),
            'value' => $q['value'] ?? ($o['valueString'] ?? ($o['valueCodeableConcept']['coding'][0]['display'] ?? $o['valueCodeableConcept']['coding'][0]['code'] ?? '')),
            'unit' => $q['unit'] ?? '',
            'range' => $range['text'] ?? '',
            'flag' => $flag,
            'abnormal' => $flag !== null && $flag !== 'N',
            'status' => $o['status'] ?? '',
            'effective' => $o['effectiveDateTime'] ?? null,
        ];
    }

    private function imagingRow(array $s): array
    {
        $accession = '';
        foreach ($s['identifier'] ?? [] as $identifier) {
            if (($identifier['system'] ?? null) === 'urn:hl7v2:obr-3') {
                $accession = (string) ($identifier['value'] ?? '');
                break;
            }
        }
        $modalities = array_filter(
            array_map(fn ($m) => (string) ($m['code'] ?? ''), $s['modality'] ?? []),
            fn (string $code) => $code !== '',
        );

        return [
            'id' => $s['id'],
            'accession' => $accession,
            'description' => $s['description'] ?? '',
            'modality' => implode(', ', $modalities),
            'series' => $s['numberOfSeries'] ?? count($s['series'] ?? []),
            'instances' => $s['numberOfInstances'] ?? 0,
            'started' => $s['started'] ?? null,
            'status' => $s['status'] ?? '',
        ];
    }

    /** Thrown-away helper so controllers can tell "gateway down" from "gateway said no". */
    public static function isDown(\Throwable $e): bool
    {
        return $e instanceof ConnectionException;
    }
}
