#!/bin/bash

dotnet run --project mk-keys.csproj -- make-keys "relkeys-p384"
dotnet run --project mk-keys.csproj -- sign-keys "relkeys-p384.pub" ../../src/dnvm/Resources/root-p384.pub