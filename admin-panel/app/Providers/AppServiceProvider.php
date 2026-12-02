<?php

namespace App\Providers;

use App\Services\FhirClient;
use App\Services\TurnaroundClient;
use Illuminate\Support\ServiceProvider;

class AppServiceProvider extends ServiceProvider
{
    /**
     * Register any application services.
     */
    public function register(): void
    {
        $this->app->singleton(FhirClient::class, fn () => new FhirClient(config('services.gateway.url')));
        $this->app->singleton(TurnaroundClient::class, fn () => new TurnaroundClient(config('services.turnaround.url')));
    }

    /**
     * Bootstrap any application services.
     */
    public function boot(): void
    {
        //
    }
}
