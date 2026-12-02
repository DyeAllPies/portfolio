@extends('layouts.app')

@section('title', $patient['name'])

@section('content')
    <h1>{{ $patient['name'] }}</h1>
    <p class="muted">MRN {{ $patient['mrn'] }} · born {{ $patient['birthDate'] }} · {{ $patient['gender'] }}</p>

    <h2>Lab results <span class="muted">({{ count($results) }}, {{ $abnormalCount }} outside range)</span></h2>

    @if (count($results) === 0)
        <p class="muted">No results for this patient.</p>
    @else
        <table>
            <thead><tr><th>Test</th><th>LOINC</th><th>Result</th><th>Reference</th><th>Flag</th><th>Status</th><th>Time</th></tr></thead>
            <tbody>
            @foreach ($results as $r)
                <tr @class(['abnormal' => $r['abnormal']])>
                    <td>{{ $r['name'] }}</td>
                    <td class="muted">{{ $r['loinc'] }}</td>
                    <td class="num">{{ $r['value'] }} {{ $r['unit'] }}</td>
                    <td class="num muted">{{ $r['range'] }}</td>
                    <td>@if ($r['flag'])<span @class(['flag', 'abn' => $r['abnormal']])>{{ $r['flag'] }}</span>@endif</td>
                    <td>{{ $r['status'] }}</td>
                    <td class="muted">{{ $r['effective'] }}</td>
                </tr>
            @endforeach
            </tbody>
        </table>
    @endif

    <h2>Imaging studies <span class="muted">({{ count($studies) }})</span></h2>

    @if ($imagingError)
        <p class="muted">{{ $imagingError }}</p>
    @elseif (count($studies) === 0)
        <p class="muted">No imaging studies for this patient.</p>
    @else
        <table>
            <thead><tr><th>Study</th><th>Modality</th><th>Series</th><th>Instances</th><th>Accession</th><th>Status</th><th>Time</th></tr></thead>
            <tbody>
            @foreach ($studies as $s)
                <tr>
                    <td>{{ $s['description'] }}</td>
                    <td>{{ $s['modality'] }}</td>
                    <td class="num">{{ $s['series'] }}</td>
                    <td class="num">{{ $s['instances'] }}</td>
                    <td class="muted">{{ $s['accession'] }}</td>
                    <td>{{ $s['status'] }}</td>
                    <td class="muted">{{ $s['started'] }}</td>
                </tr>
            @endforeach
            </tbody>
        </table>
    @endif
@endsection
