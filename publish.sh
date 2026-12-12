#!/bin/bash
rm -rf publish/*
dotnet publish ./WoWAHStats/WoWAHStats.csproj -c Release -r linux-x64 --self-contained true -o ./publish -p:PublishSingleFile=true

