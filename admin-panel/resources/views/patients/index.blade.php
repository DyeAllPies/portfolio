@extends('layouts.app')

@section('title', 'Patients')

@section('content')
    <h1>Patients</h1>

    @if ($error)
        <div class="errors">{{ $error }}</div>
    @elseif (count($patients) === 0)
        <p class="muted">No results yet. <a href="{{ route('upload.create') }}">Send an HL7 ORU^R01 message</a> to the gateway.</p>
    @else
        <table>
            <thead><tr><th>Name</th><th>MRN</th><th>Birth date</th><th>Sex</th></tr></thead>
            <tbody>
            @foreach ($patients as $p)
                <tr>
                    <td><a href="{{ route('patients.show', $p['id']) }}">{{ $p['name'] ?: $p['id'] }}</a></td>
                    <td>{{ $p['mrn'] }}</td>
                    <td>{{ $p['birthDate'] }}</td>
                    <td>{{ $p['gender'] }}</td>
                </tr>
            @endforeach
            </tbody>
        </table>
    @endif
@endsection
