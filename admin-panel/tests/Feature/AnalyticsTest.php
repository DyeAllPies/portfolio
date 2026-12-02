<?php

namespace Tests\Feature;

use Illuminate\Support\Facades\Http;
use Tests\TestCase;

/**
 * Analytics wiring: with no measurement id the panel is unchanged; with one
 * it carries a consent banner and the module, never Google's tag itself.
 */
class AnalyticsTest extends TestCase
{
    private const GW = 'http://gateway.test';

    private const PATIENT = '/patients/pat-SYNTHMRN-SYN000123';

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

    private function withId(): void
    {
        config(['services.analytics.ga4_id' => 'G-TEST123456']);
    }

    /** The raw text of a page's analytics-config JSON, or null when absent. */
    private function configText(string $html): ?string
    {
        return preg_match('#<script type="application/json" id="analytics-config">(.*?)</script>#s', $html, $m) ? $m[1] : null;
    }

    /** The analytics-config JSON of a page, decoded. */
    private function configOf(string $html): array
    {
        $text = $this->configText($html);
        $this->assertNotNull($text, 'page has no analytics-config');

        return json_decode($text, true);
    }

    public function test_nothing_is_added_without_a_measurement_id(): void
    {
        Http::fake([self::GW.'/hl7/oru' => Http::response(self::fixture('post-ok.json'))]);
        $this->fakeGateway();
        config(['services.analytics.ga4_id' => null]);

        $pages = [
            $this->get('/'),
            $this->get('/upload'),
            $this->get(self::PATIENT),
            $this->from('/upload')->followingRedirects()->post('/upload', ['message' => 'MSH|ok']),
        ];

        foreach ($pages as $page) {
            $page->assertOk();
            foreach (['analytics-config', 'analytics-banner', 'analytics.js', 'googletagmanager'] as $needle) {
                $this->assertStringNotContainsString($needle, $page->getContent());
            }
        }
    }

    public function test_a_configured_id_adds_the_banner_and_module_but_not_the_google_tag(): void
    {
        $this->fakeGateway();
        $this->withId();

        $html = $this->get('/')->assertOk()->getContent();

        $this->assertMatchesRegularExpression('#<div id="analytics-banner"[^>]*\bhidden\b#', $html);
        $this->assertSame('G-TEST123456', $this->configOf($html)['id']);
        $this->assertStringContainsString('js/analytics.js', $html);
        $this->assertStringNotContainsString('googletagmanager.com', $html);
        $this->assertStringNotContainsString('gtag(', $html);
    }

    public function test_a_value_that_is_not_a_measurement_id_counts_as_none(): void
    {
        $this->fakeGateway();

        foreach (['UA-123456', 'G-ABC', "G-ABCDEF\n", '"><script>alert(1)</script>', ''] as $value) {
            config(['services.analytics.ga4_id' => $value]);
            $this->assertStringNotContainsString('analytics-config', $this->get('/')->assertOk()->getContent());
        }
    }

    public function test_patient_opened_is_queued_on_a_patient_page_without_patient_data(): void
    {
        $this->fakeGateway();
        $this->withId();

        $patientHtml = $this->get(self::PATIENT)->assertOk()->getContent();
        $this->assertSame([['name' => 'patient_opened']], $this->configOf($patientHtml)['events']);
        $this->assertSame([], $this->configOf($this->get('/')->getContent())['events']);

        foreach (['SYN000123', 'SYNTHMRN', 'TESTPATIENT'] as $needle) {
            $this->assertStringNotContainsString($needle, $this->configText($patientHtml));
        }
    }

    public function test_an_accepted_upload_queues_message_uploaded_for_the_next_page(): void
    {
        Http::fake([self::GW.'/hl7/oru' => Http::response(self::fixture('post-ok.json'))]);
        $this->fakeGateway();
        $this->withId();

        $this->from('/upload')
            ->post('/upload', ['message' => 'MSH|ok'])
            ->assertSessionHas('analytics', [['name' => 'message_uploaded']]);

        $html = $this->from('/upload')->followingRedirects()->post('/upload', ['message' => 'MSH|ok'])->getContent();
        $this->assertSame(['message_uploaded', 'patient_opened'], array_column($this->configOf($html)['events'], 'name'));
    }

    public function test_a_rejected_upload_queues_upload_rejected_with_the_issue_count(): void
    {
        Http::fake([self::GW.'/hl7/oru' => Http::response(self::fixture('post-422.json'), 422)]);
        $this->fakeGateway();
        $this->withId();
        $expected = [['name' => 'upload_rejected', 'params' => ['issue_count' => 2]]];

        $this->from('/upload')
            ->post('/upload', ['message' => 'MSH|bad'])
            ->assertSessionHas('analytics', $expected);

        $html = $this->from('/upload')->followingRedirects()->post('/upload', ['message' => 'MSH|bad'])->getContent();
        $this->assertSame($expected, $this->configOf($html)['events']);
    }

    public function test_no_event_when_the_gateway_is_down_or_the_message_is_empty(): void
    {
        Http::fake(['*' => Http::failedConnection()]);

        $this->from('/upload')->post('/upload', ['message' => 'MSH|ok'])->assertSessionMissing('analytics');
        $this->from('/upload')->post('/upload', ['message' => ''])->assertSessionMissing('analytics');
    }

    public function test_the_upload_form_is_marked_for_the_layout_test(): void
    {
        $this->get('/upload')->assertOk()->assertSee('data-upload-form');
    }
}
