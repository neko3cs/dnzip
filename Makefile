APP_PROJECT := src/DnZip/DnZip.csproj
TEST_DIR := src/DnZip.Tests
SOLUTION := src/DnZip.slnx

.DEFAULT_GOAL := help
.PHONY: help build test pack format coverage coverage-report mutation-test
.NOTPARALLEL:

help:
	@echo make build            Build DnZip in Debug
	@echo make test             Run all xUnit tests in Debug
	@echo make pack             Create the Release NuGet tool package in src/DnZip/nupkg/
	@echo make format           Format the solution
	@echo make coverage         Run tests and collect coverage
	@echo make coverage-report  Generate reports from collected coverage with ReportGenerator
	@echo make mutation-test    Run Stryker.NET with an 80 percent minimum score

build:
	dotnet build $(APP_PROJECT) --configuration Debug

test:
	cd "$(TEST_DIR)" && dotnet test --configuration Debug

pack:
	dotnet pack $(APP_PROJECT) --configuration Release

format:
	dotnet format $(SOLUTION)

coverage:
	cd "$(TEST_DIR)" && dotnet test --configuration Debug --collect "XPlat Code Coverage" --results-directory ./TestResults

coverage-report:
	cd "$(TEST_DIR)" && reportgenerator "-reports:./TestResults/**/coverage.cobertura.xml" "-targetdir:./TestResults/CoverageReport" "-reporttypes:TextSummary;Html" "-filefilters:-*ConsoleAppFramework*"

mutation-test:
	cd "$(TEST_DIR)" && dotnet stryker --break-at 80
