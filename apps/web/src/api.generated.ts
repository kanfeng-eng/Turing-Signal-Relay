// Generated from contracts/m1.openapi.json; do not edit manually.
export interface paths {
    "/api/lobby": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * Read the signed-in team’s AI version picker
         * @description Restrict to the authenticated account’s current team and exclude globally archived submissions. Search and the caller’s personal-hidden filter apply before pagination. The result contains no other team data and does not process or queue matches.
         */
        get: operations["getLobbyVersions"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/matches/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * Read authorized historical match detail with additive round and download metadata
         * @description Legacy match and result objects are retained. The extra rounds array maps A/B seats to red/blue independently for each game; round 3 appears only if recorded. Do not infer permissions from roles or a URL; each replay/log endpoint rechecks match, game and side.
         */
        get: operations["getMatchDetail"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/session": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /** Read the signed-in user and current workspace role */
        get: operations["getSession"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/session/csrf": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * Get a same-origin antiforgery token for the current authentication state
         * @description Keep the antiforgery cookie. Send the returned token as X-CSRF-TOKEN with login. Obtain a new token after authentication or logout before the next state-changing request; the antiforgery cookie is framework-managed.
         */
        get: operations["getSessionCsrf"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/session/login": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /** Sign in with the existing contest account */
        post: operations["loginSession"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/session/logout": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /** Sign out and clear the session cookie */
        post: operations["logoutSession"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
}
export type webhooks = Record<string, never>;
export interface components {
    schemas: {
        ApiError: {
            error: string;
        };
        CsrfToken: {
            token: string;
        };
        LobbyVersion: {
            /** @description True when the persisted version status is ready. Backend still checks eligibility, ownership, and capacity when accepting an action. */
            canSelect: boolean;
            /** Format: date-time */
            createdUtc: string;
            hidden: boolean;
            id: string;
            name: string;
            /** @description queued, compiling, ready, failed or other persisted status. */
            status: string;
            version: string;
        };
        LobbyVersionsPage: {
            /** Format: int32 */
            page: number;
            /**
             * Format: int32
             * @enum {integer}
             */
            pageSize: 25;
            teamId: string | null;
            /** Format: int32 */
            total: number;
            versions: components["schemas"]["LobbyVersion"][];
        };
        LoginInput: {
            /** Format: password */
            password: string;
            username: string;
        };
        MatchDetail: {
            match: components["schemas"]["MatchMetadata"];
            result: components["schemas"]["MatchResult"];
            rounds: components["schemas"]["MatchRound"][];
        };
        MatchGame: ({
            /** Format: int32 */
            faultSide: number;
            forfeit: boolean;
            /** @description May exist only in full-view responses for judges/authorized self-tests; public and private nested fields depend on that privilege. */
            result?: {
                [key: string]: unknown;
            } | null;
            /** @description Allowlisted competitor summary (integer half-points). */
            scoreHalfPoints?: number[] | null;
            teamBySide: (0 | 1)[];
            /**
             * Format: int32
             * @description Allowlisted competitor summary. Full-view responses nest the final snapshot in result.
             */
            tick?: number | null;
        } & {
            [key: string]: unknown;
        }) | null;
        MatchMetadata: {
            /** Format: int32 */
            attempts: number;
            /** Format: date-time */
            createdUtc: string;
            /** Format: int32 */
            decisiveAttackerTeam: number;
            diagnostic: string;
            eventName: string;
            id: string;
            /** @description Legacy classification; do not infer entitlement from kind. */
            kind: string;
            /** @description Legacy client request key; null for cross-team practice to avoid exposing invitation identifiers. */
            requestKey: string | null;
            resultDirectory: string;
            roundName: string;
            /** Format: date-time */
            scheduledUtc: string | null;
            /** Format: int32 */
            seed: number;
            seriesRulesVersion: string;
            /** @description Legacy persisted state, e.g. queued, running, completed, failed, cancelled, or disqualified. */
            status: string;
            teamAId: string;
            teamASubmissionId: string;
            /** @example Synthetic · 1.0.0 */
            teamAVersionLabel: string;
            teamBId: string;
            teamBSubmissionId: string;
            /** @example Synthetic · 1.0.0 */
            teamBVersionLabel: string;
        };
        /** @description Null when not completed. Completed competitors get the existing allowlisted score summary; eligible judge/self-test viewers receive the existing full result with additional fields. */
        MatchResult: ({
            bestGameScoreHalfPoints: number[];
            decision: string;
            /** Format: int32 */
            decisiveAttackerTeam: number;
            decisiveGame: components["schemas"]["MatchGame"];
            frontlineCaptures: number[] | null;
            games: components["schemas"]["MatchGame"][] | null;
            seriesRulesVersion: string;
            status: string;
            totalScoreHalfPoints: number[];
            urgentDeliveredCounts: number[];
            /**
             * Format: int32
             * @description A=0, B=1. -1 for legacy draw or non-awarded result.
             * @enum {integer}
             */
            winnerTeam: -1 | 0 | 1;
        } & {
            [key: string]: unknown;
        }) | null;
        MatchRound: {
            /** @enum {string} */
            blueSeat: "A" | "B";
            /** @example Synthetic · 1.0.0 */
            blueVersionLabel: string;
            /**
             * Format: int32
             * @enum {integer}
             */
            game: 1 | 2 | 3;
            /**
             * @description Relative same-origin URL. null means no completed-replay or own-team permission for this link; direct authorization is always checked again.
             * @example /api/matches/synthetic-match/logs/2/download
             */
            ownLogUrl: string | null;
            /**
             * @description Relative same-origin URL. null means no completed-replay or own-team permission for this link; direct authorization is always checked again.
             * @example /api/matches/synthetic-match/own-replay/2/download
             */
            ownReplayUrl: string | null;
            /**
             * Format: int32
             * @description 0/red, 1/blue; null when no specific own side, including self-tests and judges without a participating team.
             * @enum {integer|null}
             */
            ownSide: 0 | 1 | null;
            /** @enum {string} */
            redSeat: "A" | "B";
            /** @example Synthetic · 1.0.0 */
            redVersionLabel: string;
            /**
             * @description Relative same-origin URL. null means no completed-replay or own-team permission for this link; direct authorization is always checked again.
             * @example /api/matches/synthetic-match/view-replay/2
             */
            viewReplayUrl: string | null;
        };
        ProblemDetails: {
            detail?: string | null;
            instance?: string | null;
            /** Format: int32 */
            status?: number | null;
            title?: string | null;
            type?: string | null;
        } & {
            [key: string]: unknown;
        };
        SessionProfile: {
            isJudge: boolean;
            /** @description null if the registered player has no team. */
            teamId: string | null;
            username: string | null;
        };
    };
    responses: {
        /** @description Malformed/invalid input or invalid antiforgery token. Framework-level binder failures may omit a JSON body. */
        BadInput: {
            headers: {
                [name: string]: unknown;
            };
            content: {
                "application/json": components["schemas"]["ApiError"];
            };
        };
        /** @description No valid authenticated identity or account no longer exists. */
        Unauthorized: {
            headers: {
                [name: string]: unknown;
            };
            content?: never;
        };
    };
    parameters: {
        /** @description Current antiforgery token from /api/session/csrf; same browser cookie/session must be sent. */
        CsrfHeader: string;
    };
    requestBodies: never;
    headers: {
        /** @description Framework-managed antiforgery cookie when applicable. Keep in browser. */
        AntiforgeryCookie: string;
        /** @description Session cookie creation/expiry (headers may be repeated). Keep in browser. */
        AuthenticationCookie: string;
        /** @description Do not cache the private/identity response. */
        NoStore: string;
        /** @description Private match response; must not be cached. */
        PrivateNoStore: string;
    };
    pathItems: never;
}
export type $defs = Record<string, never>;
export interface operations {
    getLobbyVersions: {
        parameters: {
            query?: {
                /** @description Include old owner-unknown items hidden by this account; never include globally archived versions. */
                includeHidden?: boolean;
                /** @description One-based. A valid page past the last result returns an empty versions array. */
                page?: number;
                /** @description Substring in display name, version or full submission ID. Trimmed first; >100 characters after trim is rejected. */
                q?: string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description 25 entries at most. Descending createdUtc order, then ascending id. No team returns an empty list. */
            200: {
                headers: {
                    "Cache-Control": components["headers"]["NoStore"];
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["LobbyVersionsPage"];
                };
            };
            400: components["responses"]["BadInput"];
            401: components["responses"]["Unauthorized"];
        };
    };
    getMatchDetail: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                /** @description Existing disclosable match ID */
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description Legacy match + result plus R4 rounds. */
            200: {
                headers: {
                    "Cache-Control": components["headers"]["PrivateNoStore"];
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["MatchDetail"];
                };
            };
            401: components["responses"]["Unauthorized"];
            /** @description Match absent or outside the viewer's participant-team or judge scope. */
            404: {
                headers: {
                    "Cache-Control": components["headers"]["PrivateNoStore"];
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Completed result missing/unreadable. No partial or fabricated result is emitted. */
            503: {
                headers: {
                    "Cache-Control": components["headers"]["PrivateNoStore"];
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    getSession: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description Current session */
            200: {
                headers: {
                    "Cache-Control": components["headers"]["NoStore"];
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SessionProfile"];
                };
            };
            401: components["responses"]["Unauthorized"];
        };
    };
    getSessionCsrf: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description Antiforgery token */
            200: {
                headers: {
                    "Cache-Control": components["headers"]["NoStore"];
                    "Set-Cookie": components["headers"]["AntiforgeryCookie"];
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CsrfToken"];
                };
            };
        };
    };
    loginSession: {
        parameters: {
            query?: never;
            header: {
                /** @description Current antiforgery token from /api/session/csrf; same browser cookie/session must be sent. */
                "X-CSRF-TOKEN": components["parameters"]["CsrfHeader"];
            };
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["LoginInput"];
            };
        };
        responses: {
            /** @description Signed in, not persistent. Keep the same-origin session cookie and fetch a fresh CSRF token. */
            200: {
                headers: {
                    "Cache-Control": components["headers"]["NoStore"];
                    "Set-Cookie": components["headers"]["AuthenticationCookie"];
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SessionProfile"];
                };
            };
            400: components["responses"]["BadInput"];
            /** @description Login failed or account no longer exists. Some forms of 401 omit a JSON body. */
            401: {
                headers: {
                    "Cache-Control": components["headers"]["NoStore"];
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ApiError"];
                };
            };
            /** @description An authenticated user must sign out before switching accounts. */
            409: {
                headers: {
                    "Cache-Control": components["headers"]["NoStore"];
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ApiError"];
                };
            };
            /** @description Sign-in failed and the account is locked. */
            429: {
                headers: {
                    "Cache-Control": components["headers"]["NoStore"];
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ApiError"];
                };
            };
        };
    };
    logoutSession: {
        parameters: {
            query?: never;
            header: {
                /** @description Current antiforgery token from /api/session/csrf; same browser cookie/session must be sent. */
                "X-CSRF-TOKEN": components["parameters"]["CsrfHeader"];
            };
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description Signed out; no response body. */
            204: {
                headers: {
                    "Cache-Control": components["headers"]["NoStore"];
                    "Set-Cookie": components["headers"]["AuthenticationCookie"];
                    [name: string]: unknown;
                };
                content?: never;
            };
            400: components["responses"]["BadInput"];
            401: components["responses"]["Unauthorized"];
        };
    };
}
