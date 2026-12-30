#!/bin/sh
# Builds Pyxie in Docker for this machine, starts it, and opens the board: ./start.sh [repository] [Pyxie options]
# Needs only Git and Docker. The repository is a local folder whose project is opened, and imported the first time.
set -eu

fail() {
	echo "start.sh: $1" >&2
	exit 1
}

root="$(cd "$(dirname "$0")" && pwd)"

if [ $# -gt 0 ] && [ "${1#-}" = "$1" ]; then
	repository="$(cd "$1" 2>/dev/null && pwd)" || fail "There is no folder $1."
	shift
	set -- "--Workspace:Repository=$repository" "$@"
fi

command -v git >/dev/null 2>&1 || fail "Git is not installed. Install it from https://git-scm.com/downloads."
command -v docker >/dev/null 2>&1 || fail "Docker is not installed. Install it from https://docs.docker.com/get-started/get-docker/."
engine="$(docker info --format '{{.OSType}}' 2>&1)" || fail "Docker does not answer. Start it, and check that you may use it without sudo: $engine"
[ "$engine" = linux ] || fail "Docker must run Linux containers."

case "$(uname -s)" in
	Darwin) system=osx ;;
	Linux) if ls /lib/ld-musl-* >/dev/null 2>&1; then system=linux-musl; else system=linux; fi ;;
	*) fail "$(uname -s) is not supported. On Windows, run start.cmd." ;;
esac
case "$(uname -m)" in
	x86_64 | amd64) runtime="$system-x64" ;;
	arm64 | aarch64) runtime="$system-arm64" ;;
	*) fail "$(uname -m) processors are not supported." ;;
esac

app="$root/artifacts/start/$runtime"
pid="$root/artifacts/start/$runtime.pid"
if [ -f "$pid" ] && kill -0 "$(cat "$pid")" 2>/dev/null; then
	fail "Pyxie is already running from this folder. Stop it first with Ctrl+C in its terminal."
fi

echo "Building Pyxie for $runtime. The first build takes a few minutes."
image="pyxie-start:$runtime"
docker build --build-arg "RUNTIME=$runtime" --tag "$image" --file "$root/build/Dockerfile" "$root"

# The image holds files and no program, so the container is only made to copy from.
rm -rf "$app.new"
mkdir -p "$app.new"
container="$(docker create "$image" none)"
trap 'docker rm "$container" >/dev/null' EXIT
docker cp "$container:/app/." "$app.new"
docker rm "$container" >/dev/null
trap - EXIT
rm -rf "$app"
mv "$app.new" "$app"

# .NET needs ICU for languages other than English, and not every Linux machine has it.
if [ "$system" != osx ] && ! ls /usr/lib/libicuuc.so.* /usr/lib/*/libicuuc.so.* /usr/lib64/libicuuc.so.* >/dev/null 2>&1; then
	export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
fi

open_board() {
	if [ -n "${PYXIE_NO_BROWSER:-}" ]; then
		return
	elif [ "$(uname -s)" = Darwin ]; then
		open "$1" || true
	elif [ -n "${DISPLAY:-}${WAYLAND_DISPLAY:-}" ] && command -v xdg-open >/dev/null 2>&1; then
		xdg-open "$1" >/dev/null 2>&1 || true
	fi
}

# Pyxie's output is watched for the address it listens on. Ctrl+C reaches both sides of the pipe: Pyxie shuts down, and what it still prints is shown.
cd "$app"
{
	code=0
	sh -c 'echo $$ >"$0"; exec ./Pyxie.Web "$@"' "$pid" "$@" 2>&1 || code=$?
	echo "start.sh exit $code"
} | {
	trap '' INT TERM
	while IFS= read -r line; do
		case "$line" in
			"start.sh exit "*)
				rm -f "$pid"
				exit "${line#start.sh exit }"
				;;
		esac
		printf '%s\n' "$line"
		case "$line" in
			*"Now listening on: "*)
				url="${line#*Now listening on: }"
				printf '\nPyxie is running. The board is at %s\nPress Ctrl+C to stop it.\n\n' "$url"
				open_board "$url"
				;;
			*"address already in use"*)
				printf '\nAnother program, or another Pyxie, uses that address. Choose one with --urls http://localhost:5290\n\n'
				;;
		esac
	done
}
