<?php

namespace Tests\Feature;

use Illuminate\Http\Client\Request;
use Illuminate\Support\Facades\Http;
use Tests\TestCase;

/**
 * The fixtures are real responses captured from the gateway container
 * (gateway/ in this repository) for its synthetic sample message, so
 * these tests hold the panel to the gateway's actual contract.
 */
class ResultsTest extends TestCase
{
    private const GW = 'http://gateway.test';

    protected function setUp(): void
    {
        parent::setUp();
        config(['services.gateway.url' => self::GW]);
        $this->app->forgetInstance(\App\Services\FhirClient::class);
        Http::preventStrayRequests();
    }

    private static function fixture(string $name): array
    {
        return json_decode(file_get_contents(__DIR__.'/../Fixtures/gateway/'.$name), true);
    }

    private function fakeGateway(): void
    {
        Http::fake([
            self::GW.'/fhir/Patient/pat-SYNTHMRN-SYN000123' => Http::response(self::fixture('patient.json')),
            self::GW.'/fhir/Patient/*' => Http::response(['resourceType' => 'OperationOutcome'], 404),
            self::GW.'/fhir/Patient*' => Http::response(self::fixture('patients.json')),
            self::GW.'/fhir/Observation*' => Http::response(self::fixture('observations.json')),
            self::GW.'/fhir/ImagingStudy*' => Http::response(self::fixture('imagingstudies.json')),
        ]);
    }

    public function test_patient_list_shows_synthetic_patients(): void
    {
        $this->fakeGateway();

        $this->get('/')
            ->assertOk()
            ->assertSee('TESTPATIENT, ALPHA')
            ->assertSee('SYN000123')
            ->assertSee('1985-04-12')
            ->assertSee('every patient and result shown here is synthetic');
    }

    public function test_patient_page_lists_results_and_flags_the_abnormal_ones(): void
    {
        $this->fakeGateway();

        $this->get('/patients/pat-SYNTHMRN-SYN000123')
            ->assertOk()
            ->assertSee('Hemoglobin [Mass/volume] in Blood')
            ->assertSee('10.9 g/dL')
            ->assertSee('12.0-15.5')
            ->assertSee('(4, 2 outside range)')
            ->assertSee('class="abnormal"', false)
            ->assertSee('<span class="flag abn">L</span>', false)
            ->assertSee('<span class="flag">N</span>', false);

        Http::assertSent(fn (Request $r) => str_starts_with($r->url(), self::GW.'/fhir/Observation')
            && $r['patient'] === 'pat-SYNTHMRN-SYN000123');
    }

    public function test_patient_page_lists_imaging_studies(): void
    {
        $this->fakeGateway();

        $this->get('/patients/pat-SYNTHMRN-SYN000123')
            ->assertOk()
            ->assertSee('Imaging studies')
            ->assertSee('XR Chest 2 Views')
            ->assertSee('ACC7001')
            ->assertSee('2026-11-30T09:00:00Z');

        Http::assertSent(fn (Request $r) => str_starts_with($r->url(), self::GW.'/fhir/ImagingStudy')
            && $r['patient'] === 'pat-SYNTHMRN-SYN000123');
    }

    public function test_patient_page_without_studies_says_so(): void
    {
        Http::fake([self::GW.'/fhir/ImagingStudy*' => Http::response(['resourceType' => 'Bundle', 'type' => 'searchset', 'total' => 0])]);
        $this->fakeGateway();

        $this->get('/patients/pat-SYNTHMRN-SYN000123')
            ->assertOk()
            ->assertSee('No imaging studies for this patient.');
    }

    public function test_pacs_down_keeps_the_lab_results(): void
    {
        Http::fake([self::GW.'/fhir/ImagingStudy*' => Http::response(['resourceType' => 'OperationOutcome'], 502)]);
        $this->fakeGateway();

        $this->get('/patients/pat-SYNTHMRN-SYN000123')
            ->assertOk()
            ->assertSee('Imaging is not available.')
            ->assertSee('Hemoglobin [Mass/volume] in Blood');
    }

    public function test_unknown_patient_is_404(): void
    {
        $this->fakeGateway();

        $this->get('/patients/nobody')->assertNotFound();
    }

    public function test_route_rejects_ids_fhir_does_not_allow(): void
    {
        $this->get('/patients/'.str_repeat('a', 65))->assertNotFound();
    }

    public function test_gateway_down_shows_an_error_instead_of_crashing(): void
    {
        Http::fake(['*' => Http::failedConnection()]);

        $this->get('/')->assertOk()->assertSee('The lab gateway is not reachable.');
        $this->get('/patients/pat-x')->assertStatus(502);
    }

    public function test_upload_posts_er7_and_redirects_to_the_patient(): void
    {
        Http::fake([self::GW.'/hl7/oru' => Http::response(self::fixture('post-ok.json'))]);
        $message = "MSH|^~\\&|SYNTHLAB|X|Y|Z|20261130||ORU^R01|M1|P|2.5.1\rPID|1||SYN000123";

        $this->post('/upload', ['message' => $message])
            ->assertRedirect('/patients/pat-SYNTHMRN-SYN000123')
            ->assertSessionHas('status', 'Message accepted.');

        Http::assertSent(fn (Request $r) => $r->method() === 'POST'
            && $r->header('Content-Type')[0] === 'x-application/hl7-v2+er7'
            && $r->body() === $message);
    }

    public function test_rejected_upload_shows_each_gateway_issue(): void
    {
        Http::fake([self::GW.'/hl7/oru' => Http::response(self::fixture('post-422.json'), 422)]);

        $this->from('/upload')
            ->post('/upload', ['message' => 'MSH|bad'])
            ->assertRedirect('/upload')
            ->assertSessionHasErrors('message');

        $this->from('/upload')
            ->followingRedirects()
            ->post('/upload', ['message' => 'MSH|bad'])
            ->assertSee('PID-3: A patient identifier is required.')
            ->assertSee('MSH|bad');
    }

    public function test_empty_upload_is_refused_before_calling_the_gateway(): void
    {
        Http::fake();

        $this->post('/upload', ['message' => ''])->assertSessionHasErrors('message');
        Http::assertNothingSent();
    }
}
