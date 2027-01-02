#!/bin/bash
# $1 = with|without owner subject
cd /home/user/wt-i166/backend
export ASPNETCORE_ENVIRONMENT=Development E2E__ControllableClock=true
export ConnectionStrings__LupexWallet="Host=localhost;Port=5432;Database=lupex_verify_e2e;Username=postgres;Password=x"
export Auth__Mode=Transition Auth__Google__Authority=http://localhost:5966 Auth__Google__RequireHttpsMetadata=false
export Auth__Google__ClientId=e2e-client Auth__Google__ClientSecret=e2e-secret
export Auth__Google__CallbackUri=http://localhost:5086/api/v1/auth/google/callback
export Auth__Google__FrontendRedirectUris__0=http://localhost:4200/auth/callback
[ "$1" = with ] && export Auth__Google__OwnerSubject=e2e-owner-subject
exec dotnet run --no-build --project src/Host/LupexWallet.Api --urls http://localhost:5086
