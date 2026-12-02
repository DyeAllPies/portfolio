@extends('layouts.app')

@section('title', 'Send HL7 message')

@section('content')
    <h1>Send an HL7 v2 ORU^R01 message</h1>
    <p class="muted">The panel posts it to the gateway, which validates it and maps it to FHIR. Use synthetic data only.</p>

    @if ($errors->any())
        <div class="errors">
            <strong>The gateway rejected the message:</strong>
            <ul>@foreach ($errors->all() as $e)<li>{{ $e }}</li>@endforeach</ul>
        </div>
    @endif

    <div id="hl7-precheck" class="errors" role="alert" hidden></div>

    <form data-upload-form data-hl7-precheck data-glue="{{ asset('wasm/hl7_validator.js') }}" method="post" action="{{ route('upload.store') }}">
        @csrf
        <textarea name="message" required>{{ old('message') }}</textarea>
        <p><button type="submit">Send</button></p>
    </form>
    <script type="module" src="{{ asset('js/hl7-precheck.js') }}"></script>
@endsection
