/** One copied table (docs/api/openapi.yaml, ProdCopyResult.tables). */
export interface ProdCopyTable {
  schema: string;
  table: string;
  rows: number;
}

/** POST /maintenance/prod-copy — the stand's data replaced by a copy of production (ADR-0016). */
export interface ProdCopyResult {
  startedAt: string;
  finishedAt: string;
  tables: ProdCopyTable[];
  /** Migrations of the stand's version applied on top of production data, «schema: id». */
  appliedMigrations: string[];
}
