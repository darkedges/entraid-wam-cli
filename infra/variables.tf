variable "tenant_id" {
  description = "Microsoft Entra directory (tenant) ID."
  type        = string

  validation {
    condition     = can(regex("^[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}$", var.tenant_id))
    error_message = "tenant_id must be a GUID."
  }
}

variable "name_prefix" {
  description = "Prefix for the app registration names."
  type        = string
  default     = "prtcli"
}

variable "api_base_url" {
  description = "URL written into the generated CLI config."
  type        = string
  default     = "http://localhost:5080"
}

variable "grant_admin_consent" {
  description = "Grant tenant-wide consent for the CLI to call the API. Needs an admin role that can grant consent."
  type        = bool
  default     = true
}

variable "assigned_user_object_ids" {
  description = "If non-empty, only these users (object IDs) can sign in to the CLI."
  type        = set(string)
  default     = []
}
