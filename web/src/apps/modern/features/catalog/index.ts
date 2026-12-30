import type { CatalogClient } from './catalogClient';
import { fakeCatalogClient } from './fakeCatalogClient';
import { httpCatalogClient } from './httpCatalogClient';

/** I dati di prova si attivano solo a mano: localStorage.setItem('jellyfishDemo', '1') e ricarica. */
const isDemoEnabled = () => {
    try {
        return localStorage.getItem('jellyfishDemo') === '1';
    } catch {
        return false;
    }
};

/** Il client vero si spegne da solo se il plugin manca o il modulo e' spento. */
export const catalogClient: CatalogClient = isDemoEnabled() ? fakeCatalogClient : httpCatalogClient;
