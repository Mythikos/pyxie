# Pyxie's base sandbox image. A project's image starts FROM it and adds the project's own build tools.
FROM node:24-bookworm-slim

# Every later RUN, here and in each project's image built on this one, runs through this link to /bin/sh. The build cache records its path with each step, which is how Pyxie finds and removes the cache its old builds left (SandboxNames.BuildShell).
RUN ln -s /bin/sh /usr/local/bin/pyxie-build-sh
SHELL ["/usr/local/bin/pyxie-build-sh", "-c"]

RUN apt-get update \
	&& apt-get install -y --no-install-recommends git ca-certificates curl procps iptables ipset dnsutils python3 \
	&& rm -rf /var/lib/apt/lists/*

RUN npm install -g @anthropic-ai/claude-code @openai/codex @deepseek-ai/dsh@0.2.2-rc.5 \
	&& npm cache clean --force

# The Antigravity CLI is a single binary, not an npm package. The release and its checksums come from the manifests its installer reads.
RUN case "$(dpkg --print-architecture)" in \
		amd64) file=linux-x64/cli_linux_x64.tar.gz; sum=3b9749fb83e1b10b22aa168449467d417b216a1dac595d574453f86c7f8022c46004381f9d5bf8898b44dd5bbc6cbacc9abc3c4b338dbcafb02f4962f36bb1f8 ;; \
		arm64) file=linux-arm/cli_linux_arm64.tar.gz; sum=e9133262ff02b247489eca683d912334033875cc86e59300fcaa237b84696d7b66de345a69abdec01fa15a7fd4876abbd4d87347f06a8128ff891e89c664984e ;; \
		*) echo "Antigravity has no build for $(dpkg --print-architecture)." >&2; exit 1 ;; \
	esac \
	&& curl -fsSL -o /tmp/agy.tar.gz "https://storage.googleapis.com/antigravity-public/antigravity-cli/1.6.5-6320729260687360/$file" \
	&& echo "$sum  /tmp/agy.tar.gz" | sha512sum -c - \
	&& tar -xzf /tmp/agy.tar.gz -C /tmp antigravity \
	&& install -m 0755 -o root -g root /tmp/antigravity /usr/local/bin/agy \
	&& rm /tmp/agy.tar.gz /tmp/antigravity

COPY pyxie-sandbox pyxie-owner pyxie-firewall pyxie-exec pyxie-attach /usr/local/bin/
RUN chmod 755 /usr/local/bin/pyxie-sandbox /usr/local/bin/pyxie-owner /usr/local/bin/pyxie-firewall /usr/local/bin/pyxie-exec /usr/local/bin/pyxie-attach \
	&& mkdir -p /work /pyxie \
	&& install -d -m 0700 -o node -g node /pyxie/auth \
	&& chown node:node /work

# The start script runs as root only to match the node user to the output folder and set the firewall; every command runs as the node user, which cannot change it.
ENV HOME=/home/node \
	DISABLE_AUTOUPDATER=1 \
	AGY_CLI_DISABLE_AUTO_UPDATE=true
WORKDIR /work
ENTRYPOINT ["/usr/local/bin/pyxie-sandbox"]
