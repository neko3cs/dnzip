APP_PROJECT := src/DnZip/DnZip.csproj
TEST_DIR := src/DnZip.Tests
SOLUTION := src/DnZip.slnx
ARTIFACTS_DIR := $(CURDIR)/artifacts
COVERAGE_DIR := $(ARTIFACTS_DIR)/coverage
PACKAGE_DIR := $(ARTIFACTS_DIR)/packages
RELEASE_PACKAGE_DIR := $(ARTIFACTS_DIR)/release-packages

.DEFAULT_GOAL := help
.PHONY: help build test pack pack-release publish-win-x64 check format-check format coverage coverage-report mutation-test security-audit
.NOTPARALLEL:

help:
	@echo make                  Show available targets
	@echo make build            Restore dependencies and build DnZip in Release
	@echo make test             Run all xUnit tests in Release
	@echo make coverage         Run tests and write coverage to artifacts/coverage/
	@echo make pack             Create the NuGet tool package in artifacts/packages/
	@echo make pack-release     Create the Windows x64 and portable NuGet packages on Windows
	@echo make publish-win-x64  Create the Windows x64 Native AOT executable in artifacts/win-x64/
	@echo make check            Check formatting, build, test, and pack
	@echo make format-check     Check solution formatting without writing changes
	@echo make format           Format the solution
	@echo make coverage-report  Generate reports from collected coverage with ReportGenerator
	@echo make mutation-test    Run Stryker.NET with an 80 percent minimum score
	@echo make security-audit   Audit direct and transitive dependencies for vulnerabilities

build:
	dotnet build $(APP_PROJECT) --configuration Release

test:
	cd "$(TEST_DIR)" && dotnet test --configuration Release

pack:
	dotnet pack $(APP_PROJECT) --configuration Release --output "$(PACKAGE_DIR)"

pack-release:
	dotnet pack $(APP_PROJECT) --configuration Release -p:PackDnZipRelease=true --output "$(RELEASE_PACKAGE_DIR)"

publish-win-x64:
	dotnet publish $(APP_PROJECT) --configuration Release --runtime win-x64 -p:PublishAot=true --output "$(ARTIFACTS_DIR)/win-x64"

check: format-check build test pack

format-check:
	dotnet format $(SOLUTION) --verify-no-changes

format:
	dotnet format $(SOLUTION)

coverage:
	cd "$(TEST_DIR)" && dotnet test --configuration Release --collect "XPlat Code Coverage" --results-directory "$(COVERAGE_DIR)"

coverage-report:
	cd "$(TEST_DIR)" && reportgenerator "-reports:$(COVERAGE_DIR)/**/coverage.cobertura.xml" "-targetdir:$(COVERAGE_DIR)/report" "-reporttypes:TextSummary;Html" "-filefilters:-*ConsoleAppFramework*"

mutation-test:
	cd "$(TEST_DIR)" && dotnet stryker --break-at 80

security-audit:
	dotnet restore $(APP_PROJECT) --force-evaluate -p:NuGetAudit=true -p:NuGetAuditMode=all -p:NuGetAuditLevel=high -p:WarningsAsErrors=NU1903%3BNU1904
	dotnet package list --project $(APP_PROJECT) --vulnerable --include-transitive
