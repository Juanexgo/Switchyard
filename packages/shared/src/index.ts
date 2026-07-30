export type OrganizationRole = "owner" | "admin" | "developer" | "viewer";

export interface OrganizationSummary {
  id: string;
  name: string;
  slug: string;
  role: OrganizationRole;
}
