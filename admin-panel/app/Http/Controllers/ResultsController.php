<?php

namespace App\Http\Controllers;

use App\Services\FhirClient;
use Illuminate\Http\Client\ConnectionException;
use Illuminate\Http\Client\RequestException;
use Illuminate\Http\RedirectResponse;
use Illuminate\Http\Request;
use Illuminate\View\View;

class ResultsController extends Controller
{
    public function __construct(private readonly FhirClient $fhir)
    {
    }

    public function index(): View
    {
        try {
            return view('patients.index', ['patients' => $this->fhir->patients(), 'error' => null]);
        } catch (ConnectionException|RequestException $e) {
            return view('patients.index', ['patients' => [], 'error' => 'The lab gateway is not reachable.']);
        }
    }

    public function show(string $id): View
    {
        try {
            $patient = $this->fhir->patient($id);
        } catch (ConnectionException|RequestException $e) {
            abort(502, 'The lab gateway is not reachable.');
        }
        abort_if($patient === null, 404);

        $results = $this->fhir->observations($id);

        try {
            $studies = $this->fhir->imagingStudies($id);
            $imagingError = null;
        } catch (ConnectionException|RequestException $imagingFailure) {
            $studies = [];
            $imagingError = 'Imaging is not available.';
        }

        return view('patients.show', [
            'patient' => $patient,
            'results' => $results,
            'studies' => $studies,
            'imagingError' => $imagingError,
            'analyticsEvents' => [['name' => 'patient_opened']],
            'abnormalCount' => count(array_filter($results, fn ($r) => $r['abnormal'])),
        ]);
    }

    public function create(): View
    {
        return view('upload');
    }

    public function store(Request $request): RedirectResponse
    {
        $data = $request->validate(['message' => ['required', 'string', 'max:65536']]);

        try {
            $result = $this->fhir->postOru($data['message']);
        } catch (ConnectionException $e) {
            return back()->withInput()->withErrors(['message' => 'The lab gateway is not reachable.']);
        }

        if (! $result['ok']) {
            return back()->withInput()->withErrors(['message' => $result['issues']])
                ->with('analytics', [['name' => 'upload_rejected', 'params' => ['issue_count' => count($result['issues'])]]]);
        }

        return $result['patientId']
            ? redirect()->route('patients.show', $result['patientId'])->with('status', 'Message accepted.')->with('analytics', [['name' => 'message_uploaded']])
            : redirect()->route('patients.index')->with('status', 'Message accepted.')->with('analytics', [['name' => 'message_uploaded']]);
    }
}
