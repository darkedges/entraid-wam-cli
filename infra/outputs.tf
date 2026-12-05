# None of these values are secrets.

output "api_env" {
  description = "Contents for api/.env"
  value       = <<-EOT
    TENANT_ID=${var.tenant_id}
    API_CLIENT_ID=${azuread_application.api.client_id}
  EOT
}

output "mycli_json" {
  description = "Contents for publish/mycli.json"
  value = jsonencode({
    TENANT_ID     = var.tenant_id
    CLI_CLIENT_ID = azuread_application.cli.client_id
    API_SCOPE     = "api://${azuread_application.api.client_id}/access_as_user"
    API_BASE_URL  = var.api_base_url
  })
}
