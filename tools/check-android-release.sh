#!/usr/bin/env bash
# Builds samples/PhoneHello for Android in Release against the packages of a folder, as it is and with trimming off.
# Nothing is started: ahead-of-time code in an app that is not trimmed aborts at the start (see OpenAvalon.Sdk's Sdk.targets), so
# the check is what the APK contains. Needs the android workload, an Android SDK and a JDK.
# Usage: check-android-release.sh <feed folder> <version> [package cache folder]
set -euo pipefail
feed="$(cd "$1" && pwd)"; version="$2"
sample="$(cd "$(dirname "$0")/.." && pwd)/samples/PhoneHello"
work="$(mktemp -d)"; trap 'rm -rf "${work}" || true' EXIT
packages="${3:-${work}/packages}"
cat > "${work}/nuget.config" <<XML
<configuration><packageSources><clear />
  <add key="local" value="${feed}" />
  <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
</packageSources></configuration>
XML
failed=0
check() { # <name> <yes|no: ahead-of-time code> [arguments of dotnet build]
  local name="$1" expected="$2" found=no apk; shift 2
  mkdir "${work}/${name}"
  (cd "${sample}" && tar --exclude bin --exclude obj -cf - .) | tar -xf - -C "${work}/${name}"
  # The sample has a nuget.config of its own, for a folder of this repository.
  find "${work}/${name}" -maxdepth 1 -iname nuget.config -delete
  cp "${work}/nuget.config" "${work}/${name}/nuget.config"
  sed "s#OpenAvalon.Sdk/[^\"]*\"#OpenAvalon.Sdk/${version}\"#" "${sample}/PhoneHello.csproj" > "${work}/${name}/PhoneHello.csproj"
  # Not -f: the restore would still ask for the workload of iOS.
  if ! (cd "${work}/${name}" && NUGET_PACKAGES="${packages}" dotnet build PhoneHello.csproj -c Release \
      -p:TargetFrameworks=net10.0-android -v:q -nologo -nodeReuse:false "$@"); then
    echo "FAIL ${name}: does not build" >&2; failed=1; return
  fi
  apk="$(find "${work}/${name}/bin/Release" -name '*-Signed.apk')"
  if [[ ! -f "${apk}" ]]; then echo "FAIL ${name}: no signed APK" >&2; failed=1; return; fi
  unzip -l "${apk}" > "${work}/${name}.txt"
  if ! grep -q 'libprogpu_native_dawn\.so' "${work}/${name}.txt"; then echo "FAIL ${name}: ProGPU's engine is missing" >&2; failed=1; return; fi
  if grep -q '/libaot-' "${work}/${name}.txt"; then found=yes; fi
  if [[ "${found}" != "${expected}" ]]; then
    echo "FAIL ${name}: ahead-of-time code: ${found}, expected ${expected}" >&2; failed=1; return
  fi
  echo "ok ${name}: $(($(wc -c < "${apk}") / 1048576)) MB, ahead-of-time code: ${found}"
}
check default yes
check untrimmed no -p:AndroidLinkMode=None
exit "${failed}"
