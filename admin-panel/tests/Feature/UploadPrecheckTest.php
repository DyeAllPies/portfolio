<?php

namespace Tests\Feature;

use Illuminate\Support\Facades\Http;
use Tests\TestCase;

/**
 * The upload page carries the in-browser check (public/js/hl7-precheck.js and
 * the WebAssembly validator it loads); the gateway's own check stays the
 * authority, so a rejected upload still shows the gateway's issues.
 */
class UploadPrecheckTest extends TestCase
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

    public function test_the_upload_page_carries_the_browser_check(): void
    {
        $html = $this->get('/upload')->assertOk()->getContent();

        foreach (['js/hl7-precheck.js', 'data-hl7-precheck', 'wasm/hl7_validator.js', 'id="hl7-precheck"'] as $needle) {
            $this->assertStringContainsString($needle, $html);
        }
    }

    public function test_the_result_box_is_hidden_and_sits_above_the_form(): void
    {
        $html = $this->get('/upload')->assertOk()->getContent();

        $this->assertMatchesRegularExpression('#<div id="hl7-precheck" class="errors" role="alert" hidden></div>#', $html);
        $this->assertLessThan(strpos($html, '<form'), strpos($html, 'id="hl7-precheck"'));
    }

    public function test_the_form_keeps_its_analytics_hook_beside_the_check_with_and_without_an_id(): void
    {
        $formTag = '#<form\b[^>]*\bdata-upload-form\b[^>]*\bdata-hl7-precheck\b[^>]*\bdata-glue="[^"]*/wasm/hl7_validator\.js"#';

        $without = $this->get('/upload')->assertOk()->getContent();
        $this->assertMatchesRegularExpression($formTag, $without);
        $this->assertStringNotContainsString('js/analytics.js', $without);

        config(['services.analytics.ga4_id' => 'G-TEST123456']);
        $with = $this->get('/upload')->assertOk()->getContent();
        $this->assertMatchesRegularExpression($formTag, $with);
        $this->assertStringContainsString('js/analytics.js', $with);
        $this->assertStringContainsString('js/hl7-precheck.js', $with);
    }

    public function test_a_message_the_browser_let_through_is_still_checked_by_the_gateway(): void
    {
        Http::fake([self::GW.'/hl7/oru' => Http::response(self::fixture('post-422.json'), 422)]);

        $this->from('/upload')
            ->post('/upload', ['message' => 'MSH|bad'])
            ->assertRedirect('/upload')
            ->assertSessionHasErrors('message');

        $this->from('/upload')
            ->followingRedirects()
            ->post('/upload', ['message' => 'MSH|bad'])
            ->assertSee('The gateway rejected the message:')
            ->assertSee('PID-3: A patient identifier is required.')
            ->assertSee('data-hl7-precheck', false);
    }
}
