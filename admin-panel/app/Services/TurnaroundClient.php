<?php

namespace App\Services;

use Illuminate\Http\Client\PendingRequest;
use Illuminate\Support\Facades\Http;

/**
 * Calls the served turnaround-risk model (ml/turnaround/ in this repository)
 * and shapes its answer for the view. The model's explanation order is kept.
 */
class TurnaroundClient
{
    private const LABELS = [
        'care_unit' => 'Care unit',
        'panel' => 'Panel',
        'hour' => 'Hour of collection',
        'weekend' => 'Weekend',
    ];

    public function __construct(private readonly string $baseUrl)
    {
    }

    private function http(): PendingRequest
    {
        return Http::baseUrl(rtrim($this->baseUrl, '/'))
            ->acceptJson()
            ->timeout(5);
    }

    /**
     * @return array{risk:float, percent:string, targetMin:int, model:string, note:string, explanation:list<array{feature:string, value:string, contribution:string, direction:string}>}
     */
    public function predict(string $careUnit, string $panel, string $collectedAt): array
    {
        $json = $this->http()
            ->asJson()
            ->post('/predict', [
                'care_unit' => $careUnit,
                'panel' => $panel,
                'collected_at' => $collectedAt,
            ])
            ->throw()
            ->json();

        return [
            'risk' => (float) $json['risk'],
            'percent' => number_format($json['risk'] * 100, 1).'%',
            'targetMin' => (int) $json['target_min'],
            'model' => (string) $json['model'],
            'note' => (string) $json['note'],
            'explanation' => array_map(fn (array $e) => [
                'feature' => self::LABELS[$e['feature']] ?? $e['feature'],
                'value' => $e['feature'] === 'weekend' ? ($e['value'] ? 'yes' : 'no') : (string) $e['value'],
                'contribution' => sprintf('%+.2f', $e['contribution']),
                'direction' => $e['contribution'] >= 0 ? 'raises' : 'lowers',
            ], $json['explanation']),
        ];
    }
}
