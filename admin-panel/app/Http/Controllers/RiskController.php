<?php

namespace App\Http\Controllers;

use App\Services\TurnaroundClient;
use Illuminate\Http\Client\ConnectionException;
use Illuminate\Http\Client\RequestException;
use Illuminate\Http\Request;
use Illuminate\Validation\Rule;
use Illuminate\View\View;

class RiskController extends Controller
{
    public function __construct(private readonly TurnaroundClient $model)
    {
    }

    public function create(): View
    {
        return view('risk');
    }

    public function store(Request $request)
    {
        $data = $request->validate([
            'care_unit' => ['required', Rule::in(['Emergency', 'Inpatient', 'Outpatient'])],
            'panel' => ['required', Rule::in(['CBC', 'Glucose'])],
            // ISO 8601 with an offset: a naive timestamp is refused before the model is called.
            'collected_at' => ['required', 'string', 'regex:/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d+)?)?(Z|[+-]\d{2}:\d{2})$/'],
        ]);

        try {
            $result = $this->model->predict($data['care_unit'], $data['panel'], $data['collected_at']);
        } catch (ConnectionException $e) {
            return back()->withInput()->withErrors(['model' => 'The turnaround model is not reachable.']);
        } catch (RequestException $e) {
            return back()->withInput()->withErrors(['model' => 'The turnaround model answered HTTP '.$e->response->status().'.']);
        }

        return view('risk', ['estimate' => $result, 'input' => $data]);
    }
}
