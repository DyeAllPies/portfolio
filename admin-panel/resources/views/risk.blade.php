@extends('layouts.app')

@section('title', 'Turnaround risk')

@section('content')
    @php
        $pick = fn (string $key) => isset($input) ? ($input[$key] ?? '') : old($key, '');
    @endphp
    <h1>Turnaround risk</h1>
    <p class="muted">Estimates whether a lab order will miss its care unit's turnaround target, from a model trained on synthetic orders.</p>

    @if ($errors->any())
        <div class="errors">
            <ul>@foreach ($errors->all() as $e)<li>{{ $e }}</li>@endforeach</ul>
        </div>
    @endif

    <form method="post" action="{{ route('risk.store') }}">
        @csrf
        <p>
            <label>Care unit<br>
                <select name="care_unit">
                    @foreach (['Emergency', 'Inpatient', 'Outpatient'] as $unit)
                        <option value="{{ $unit }}" @selected($pick('care_unit') === $unit)>{{ $unit }}</option>
                    @endforeach
                </select>
            </label>
        </p>
        <p>
            <label>Panel<br>
                <select name="panel">
                    @foreach (['CBC', 'Glucose'] as $panel)
                        <option value="{{ $panel }}" @selected($pick('panel') === $panel)>{{ $panel }}</option>
                    @endforeach
                </select>
            </label>
        </p>
        <p>
            <label>Collected at<br>
                <input type="text" name="collected_at" value="{{ $pick('collected_at') }}" placeholder="2026-11-10T07:54:00-03:00" size="32" required>
            </label><br>
            <span class="muted">ISO 8601 with an offset</span>
        </p>
        <p><button type="submit">Estimate</button></p>
    </form>

    @isset($estimate)
        <h2>{{ $estimate['percent'] }}</h2>
        <p>chance of missing the {{ $estimate['targetMin'] }}-minute target</p>
        <p class="muted">Target: {{ $estimate['targetMin'] }} minutes · Model: {{ $estimate['model'] }}</p>

        <table>
            <thead>
                <tr><th>Feature</th><th>Value</th><th>Contribution (log-odds)</th><th>Direction</th></tr>
            </thead>
            <tbody>
                @foreach ($estimate['explanation'] as $row)
                    <tr>
                        <td>{{ $row['feature'] }}</td>
                        <td>{{ $row['value'] }}</td>
                        <td class="num">{{ $row['contribution'] }}</td>
                        <td>{{ $row['direction'] }}</td>
                    </tr>
                @endforeach
            </tbody>
        </table>

        <p class="muted">{{ $estimate['note'] }}</p>
    @endisset
@endsection
