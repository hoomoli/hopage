# frozen_string_literal: true

require "yaml"

workflow_path = File.expand_path("../.github/workflows/container.yml", __dir__)
source = File.read(workflow_path)
workflow = YAML.safe_load(source, aliases: true)
jobs = workflow.fetch("jobs")

def assert(condition, message)
  raise message unless condition
end

def step_named(job, name)
  job.fetch("steps").find { |step| step["name"] == name }
end

events = workflow.fetch(true)
assert(events.keys.sort == %w[pull_request push workflow_dispatch],
       "Container workflow events changed unexpectedly")
assert(events.fetch("push").fetch("branches") == ["main"],
       "Only main may trigger branch pushes")
assert(events.fetch("push").fetch("tags") == ["v*"],
       "Version tag publishing must remain enabled")

assert(workflow.fetch("permissions") == { "contents" => "read" },
       "Top-level workflow permissions must remain read-only")

build_steps = jobs.values.flat_map { |job| job.fetch("steps", []) }
                  .select { |step| step["uses"]&.start_with?("docker/build-push-action@") }
assert(build_steps.length == 3, "Expected exactly three container build steps")
build_steps.each do |step|
  inputs = step.fetch("with")
  assert(inputs["push"] == false, "Container builds must not push directly")
  assert(inputs["provenance"] == false, "Pre-scan Buildx provenance must stay disabled")
  assert(inputs["sbom"] == false, "Pre-scan Buildx SBOM generation must stay disabled")
  assert(inputs["load"] == true && !inputs.key?("outputs"),
         "Scanned container builds must load into the runner before archive export")
  assert(!inputs.key?("cache-to"),
         "Container builds must not upload unscanned BuildKit cache")
end

trivy_steps = jobs.values.flat_map { |job| job.fetch("steps", []) }
                  .select { |step| step["uses"]&.start_with?("aquasecurity/trivy-action@") }
assert(trivy_steps.length == 3, "Expected one combined Trivy scan per container build")
trivy_steps.each do |step|
  inputs = step.fetch("with")
  assert(inputs["scanners"] == "secret,vuln",
         "Each image scan must cover secrets and vulnerabilities together")
  assert(!inputs.key?("severity") && inputs["ignore-unfixed"] == true,
         "Combined scans must retain every secret while filtering unfixed vulnerabilities")
  assert(inputs["format"] == "json" && inputs["exit-code"] == "0",
         "Combined scans must emit one report for the repository policy checker")
end

%w[container-check release-amd64 release-arm64].each do |name|
  job = jobs.fetch(name)
  uses = job.fetch("steps").map { |step| step["uses"] }.compact
  assert(uses.none? { |action| action.start_with?("docker/setup-buildx-action@") },
         "Native archive build job #{name} must use the runner's Docker driver")
  archive_step = job.fetch("steps").find { |step| step["name"]&.start_with?("Export ") }
  assert(archive_step&.fetch("run", "")&.include?("docker image save"),
         "Native archive build job #{name} must export its loaded image for scanning")
end

%w[publish-amd64-tags publish-arm64-tags].each do |name|
  uses = jobs.fetch(name).fetch("steps").map { |step| step["uses"] }.compact
  assert(uses.none? { |action| action.start_with?("docker/setup-buildx-action@") },
         "Imagetools-only job #{name} must use the runner's existing Buildx")
end

assert(!jobs.fetch("secret-scan").key?("needs"),
       "Repository secret scanning must be the first CI gate")

%w[verify verify-format verify-frontend container-check release-amd64 release-arm64].each do |name|
  assert(Array(jobs.fetch(name).fetch("needs")) == ["secret-scan"],
         "CI job #{name} must wait only for repository secret scanning")
end

{
  "publish-amd64-candidate" => %w[secret-scan verify verify-format verify-frontend release-amd64],
  "publish-arm64-candidate" => %w[secret-scan verify verify-format verify-frontend release-arm64]
}.each do |name, required_gates|
  actual_gates = Array(jobs.fetch(name).fetch("needs"))
  assert(actual_gates.sort == required_gates.sort,
         "Candidate publisher #{name} must wait for every read-only gate")
end

assert(step_named(jobs.fetch("verify"), "Verify container workflow policy"),
       "Source verification must enforce the container workflow policy")
assert(step_named(jobs.fetch("verify"), "Test Trivy image report policy"),
       "Source verification must test the combined image scan policy")

architectures = {
  "amd64" => {
    event: "push",
    publisher: "publish-amd64-tags",
    attester: "attest-amd64-provenance",
    publish_step: "Publish amd64 tags from scanned image",
    resolve_step: "Resolve final amd64 SHA digest",
    subject_digest: "${{ needs.publish-amd64-tags.outputs.subject_digest }}"
  },
  "arm64" => {
    event: "workflow_dispatch",
    publisher: "publish-arm64-tags",
    attester: "attest-arm64-provenance",
    publish_step: "Publish arm64 tags from scanned image",
    resolve_step: "Resolve final arm64 SHA digest",
    subject_digest: "${{ needs.publish-arm64-tags.outputs.subject_digest }}"
  }
}

registry_write_jobs = jobs.select do |_name, job|
  job.fetch("permissions", {})["packages"] == "write"
end
registry_write_jobs.each do |name, job|
  uses = job.fetch("steps", []).map { |step| step["uses"] }.compact
  assert(uses.none? { |action| action.start_with?("actions/checkout@") },
         "Registry-write job #{name} must not check out repository source")
  assert(uses.none? { |action| action.start_with?("docker/build-push-action@") },
         "Registry-write job #{name} must not build images")
end

architectures.each do |architecture, config|
  publisher = jobs.fetch(config.fetch(:publisher))
  assert(publisher.fetch("permissions") == { "packages" => "write" },
         "Final #{architecture} publisher must keep packages-only write access")
  assert(publisher.fetch("outputs").fetch("subject_digest") == "${{ steps.subject.outputs.digest }}",
         "Final #{architecture} publisher must expose the resolved SHA digest")

  publish_index = publisher.fetch("steps").index { |step| step["name"] == config.fetch(:publish_step) }
  resolve_index = publisher.fetch("steps").index { |step| step["name"] == config.fetch(:resolve_step) }
  assert(publish_index && resolve_index && resolve_index > publish_index,
         "Final #{architecture} digest must be resolved after tag publication")

  resolve = publisher.fetch("steps").fetch(resolve_index)
  assert(resolve["id"] == "subject", "Final #{architecture} digest step must have id subject")
  resolve_run = resolve.fetch("run")
  assert(resolve_run.include?("docker buildx imagetools inspect") &&
         resolve_run.include?("--format '{{.Manifest.Digest}}'"),
         "Final #{architecture} digest must come from the published SHA manifest descriptor")

  attester = jobs.fetch(config.fetch(:attester))
  assert(attester["if"] == "github.event_name == '#{config.fetch(:event)}'",
         "#{architecture} provenance event must match its release path")
  assert(attester["needs"] == config.fetch(:publisher),
         "#{architecture} provenance must wait for final tag publication")
  assert(attester.fetch("permissions") == {
           "id-token" => "write",
           "attestations" => "write",
           "packages" => "write"
         }, "#{architecture} provenance permissions are not minimal")

  steps = attester.fetch("steps")
  assert(steps.length == 3,
         "#{architecture} provenance job must only log in, attest, and log out")
  login, action, logout = steps
  assert(login["uses"] == "docker/login-action@af1e73f918a031802d376d3c8bbc3fe56130a9b0",
         "#{architecture} provenance registry login pin changed")
  assert(login.fetch("with") == {
           "registry" => "${{ env.REGISTRY }}",
           "username" => "${{ github.actor }}",
           "password" => "${{ secrets.GITHUB_TOKEN }}"
         }, "#{architecture} provenance registry login changed unexpectedly")
  assert(action["uses"] == "actions/attest@1e69f48acb82d1966a394da916b4c1698aa569d6",
         "#{architecture} provenance action pin changed")
  inputs = action.fetch("with")
  assert(inputs == {
           "subject-name" => "${{ env.REGISTRY }}/${{ env.IMAGE_NAME }}",
           "subject-digest" => config.fetch(:subject_digest),
           "push-to-registry" => true,
           "create-storage-record" => false
         }, "#{architecture} provenance inputs changed unexpectedly")
  assert(logout["if"] == "always()" &&
         logout.fetch("run").include?("docker logout"),
         "#{architecture} provenance job must always clear registry credentials")
end

puts "container workflow policy check passed"
