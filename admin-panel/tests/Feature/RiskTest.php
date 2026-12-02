<?php

namespace Tests\Feature;

use App\Services\TurnaroundClient;
use Illuminate\Http\Client\Request;
use Illuminate\Support\Facades\Http;
use Tests\TestCase;

/**
 * The fixtures are real responses from the served turnaround model
 * (ml/turnaround/ in this repository), so these tests hold the panel
 * to the model's actual contract.
 */
class RiskTest extends TestCase
{
    private const MODEL = 'http://model.test';

    private const ORDER = [
        'care_unit' => 'Outpatient',
        'panel' => 'CBC',
        'collected_at' => '2026-11-10T07:54:00-03:00',
    ];

    protected function setUp(): void
    {
        parent::setUp();
        config(['services.turnaround.url' => self::MODEL]);
        $this->app->forgetInstance(TurnaroundClient::class);
        Http::preventStrayRequests();
    }

    private static function fixture(string $name): array
    {
        return json_decode(file_get_contents(__DIR__.'/../Fixtures/turnaround/'.$name), true);
    }

    private function fakeModel(): void
    {
        Http::fake([self::MODEL.'/predict' => Http::response(self::fixture('predict-ok.json'))]);
    }

    public function test_form_offers_the_models_inputs(): void
    {
        $this->get('/risk')
            ->assertOk()
            ->assertSee('Emergency')
            ->assertSee('Inpatient')
            ->assertSee('Outpatient')
            ->assertSee('CBC')
            ->assertSee('Glucose');
    }

    public function test_prediction_shows_risk_target_model_and_note(): void
    {
        $this->fakeModel();

        $this->post('/risk', self::ORDER)
            ->assertOk()
            ->assertSee('56.2%')
            ->assertSee('240')
            ->assertSee('logistic_regression')
            ->assertSee('Estimate from synthetic data; not a clinical or operational decision.');
    }

    public function test_order_is_posted_to_the_model_as_json(): void
    {
        $this->fakeModel();

        $this->post('/risk', self::ORDER)->assertOk();

        Http::assertSentCount(1);
        Http::assertSent(fn (Request $r) => $r->method() === 'POST'
            && $r->url() === self::MODEL.'/predict'
            && $r['care_unit'] === 'Outpatient'
            && $r['panel'] === 'CBC'
            && $r['collected_at'] === '2026-11-10T07:54:00-03:00');
    }

    public function test_explanation_is_listed_largest_first_with_signed_contributions(): void
    {
        $this->fakeModel();

        $this->post('/risk', self::ORDER)
            ->assertOk()
            ->assertSee('Care unit')
            ->assertSee('Weekend')
            ->assertSeeInOrder(['+0.78', '-0.46', '+0.16', '+0.02']);
    }

    public function test_invalid_order_is_refused_before_calling_the_model(): void
    {
        $this->post('/risk', ['care_unit' => 'Ward', 'panel' => 'CBC', 'collected_at' => '2026-11-10T07:54:00'])
            ->assertSessionHasErrors(['care_unit', 'collected_at']);

        $this->post('/risk', [...self::ORDER, 'collected_at' => '2026-11-10T07:54:00'])
            ->assertSessionHasErrors(['collected_at'])
            ->assertSessionDoesntHaveErrors(['care_unit', 'panel']);

        Http::assertNothingSent();
    }

    public function test_model_down_shows_an_error_and_keeps_the_input(): void
    {
        Http::fake(['*' => Http::failedConnection()]);

        // A stamp unlike the input's placeholder, so only a kept input can show it.
        $this->from('/risk')->followingRedirects()->post('/risk', [...self::ORDER, 'collected_at' => '2026-11-11T09:30:00+00:00'])
            ->assertSee('The turnaround model is not reachable.')
            ->assertSee('value="2026-11-11T09:30:00+00:00"', false);
    }

    public function test_model_error_names_the_http_status(): void
    {
        Http::fake([self::MODEL.'/predict' => Http::response(self::fixture('predict-422.json'), 422)]);

        $this->from('/risk')->followingRedirects()->post('/risk', self::ORDER)
            ->assertSee('The turnaround model answered HTTP 422.');
    }
}
