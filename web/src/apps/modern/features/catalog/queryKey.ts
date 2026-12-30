/** Radici delle chiavi del catalogo: la prova non condivide la cache con i dati veri. */
export const CATALOG_KEY = 'Catalog';
export const CATALOG_DEMO_KEY = 'CatalogDemo';

export const isCatalogQueryKey = (queryKey: readonly unknown[]) => (
    queryKey[0] === CATALOG_KEY || queryKey[0] === CATALOG_DEMO_KEY
);
