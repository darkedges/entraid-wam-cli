terraform {
  required_version = ">= 1.9"

  required_providers {
    azuread = {
      source  = "hashicorp/azuread"
      version = "~> 3.10"
    }
    random = {
      source  = "hashicorp/random"
      version = "~> 3.9"
    }
  }
}

# Authenticates with your Azure CLI session: az login --tenant <id> --allow-no-subscriptions
provider "azuread" {
  tenant_id = var.tenant_id
}

data "azuread_client_config" "current" {}

resource "random_uuid" "scope" {}

# --- Backend API -------------------------------------------------------------

resource "azuread_application" "api" {
  display_name     = "${var.name_prefix}-api"
  sign_in_audience = "AzureADMyOrg"
  owners           = [data.azuread_client_config.current.object_id]

  api {
    requested_access_token_version = 2 # the API only accepts v2 tokens

    oauth2_permission_scope {
      id                         = random_uuid.scope.result
      value                      = "access_as_user"
      type                       = "User"
      enabled                    = true
      admin_consent_display_name = "Access ${var.name_prefix} API"
      admin_consent_description  = "Allows the app to call the ${var.name_prefix} API as the signed-in user."
      user_consent_display_name  = "Access ${var.name_prefix} API"
      user_consent_description   = "Allows the app to call the ${var.name_prefix} API on your behalf."
    }
  }

  optional_claims {
    access_token {
      name = "preferred_username"
    }
  }

  # Managed by azuread_application_identifier_uri below.
  lifecycle {
    ignore_changes = [identifier_uris]
  }
}

# Separate resource because the URI contains the app's own client ID.
resource "azuread_application_identifier_uri" "api" {
  application_id = azuread_application.api.id
  identifier_uri = "api://${azuread_application.api.client_id}"
}

resource "azuread_service_principal" "api" {
  client_id = azuread_application.api.client_id
  owners    = [data.azuread_client_config.current.object_id]
}

# --- CLI public client -------------------------------------------------------

resource "azuread_application" "cli" {
  display_name     = "${var.name_prefix}-cli"
  sign_in_audience = "AzureADMyOrg"
  owners           = [data.azuread_client_config.current.object_id]

  # No secrets or certificates: this is a public client.
  required_resource_access {
    resource_app_id = azuread_application.api.client_id

    resource_access {
      id   = random_uuid.scope.result
      type = "Scope"
    }
  }

  # Redirect URIs are managed by azuread_application_redirect_uris below.
  lifecycle {
    ignore_changes = [public_client]
  }
}

# Separate resource because the URI contains the app's own client ID.
resource "azuread_application_redirect_uris" "cli_broker" {
  application_id = azuread_application.cli.id
  type           = "PublicClient"
  redirect_uris  = ["ms-appx-web://microsoft.aad.brokerplugin/${azuread_application.cli.client_id}"]
}

resource "azuread_service_principal" "cli" {
  client_id                    = azuread_application.cli.client_id
  owners                       = [data.azuread_client_config.current.object_id]
  app_role_assignment_required = length(var.assigned_user_object_ids) > 0
}

# Tenant-wide admin consent, so silent sign-in never needs a consent prompt.
resource "azuread_service_principal_delegated_permission_grant" "cli_to_api" {
  count = var.grant_admin_consent ? 1 : 0

  service_principal_object_id          = azuread_service_principal.cli.object_id
  resource_service_principal_object_id = azuread_service_principal.api.object_id
  claim_values                         = ["access_as_user"]
}

# Optional: restrict who can sign in to the CLI.
resource "azuread_app_role_assignment" "cli_users" {
  for_each = var.assigned_user_object_ids

  app_role_id         = "00000000-0000-0000-0000-000000000000" # default access
  principal_object_id = each.value
  resource_object_id  = azuread_service_principal.cli.object_id
}
