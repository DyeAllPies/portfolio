@if ($ga4Id)
    <div id="analytics-banner" class="consent" role="dialog" aria-label="Analytics consent" hidden>
        <span>This demo can count page views and three actions with Google Analytics. Nothing is sent unless you accept. Every record here is synthetic.</span>
        <button type="button" data-analytics-choice="granted">Accept</button>
        <button type="button" class="secondary" data-analytics-choice="denied">Decline</button>
    </div>
    <p class="wrap banner"><button type="button" class="secondary" data-analytics-reopen>Analytics settings</button></p>
    <script type="application/json" id="analytics-config">{!! json_encode(['id' => $ga4Id, 'events' => $events], JSON_HEX_TAG | JSON_HEX_AMP | JSON_HEX_APOS | JSON_HEX_QUOT) !!}</script>
    <script type="module" src="{{ asset('js/analytics.js') }}"></script>
@endif
