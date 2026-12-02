<?php

use App\Http\Controllers\ResultsController;
use App\Http\Controllers\RiskController;
use Illuminate\Support\Facades\Route;

Route::get('/', [ResultsController::class, 'index'])->name('patients.index');
Route::get('/patients/{id}', [ResultsController::class, 'show'])
    ->where('id', '[A-Za-z0-9\-\.]{1,64}')
    ->name('patients.show');
Route::get('/upload', [ResultsController::class, 'create'])->name('upload.create');
Route::post('/upload', [ResultsController::class, 'store'])->name('upload.store');
Route::get('/risk', [RiskController::class, 'create'])->name('risk.create');
Route::post('/risk', [RiskController::class, 'store'])->name('risk.store');
