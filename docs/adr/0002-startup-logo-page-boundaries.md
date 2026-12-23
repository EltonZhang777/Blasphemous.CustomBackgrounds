# Startup Logo Page boundaries

The Startup Logo Page customizes the native Landing press-any-key page rather than the separate startup splash video. The native dark full-page base remains as an underlay, the prompt silhouette and pulsing ornament are hidden while an override is active, and all native text and press-any-key behavior remain unchanged.

Startup Logo candidates use a dedicated media-only metadata contract and an explicit player configuration selection. They do not join the existing main-menu background unlock, save, or selection cycle. The first registration for a stable identifier wins; an absent, blank, or unusable selection falls back to the complete native Landing page.

This boundary keeps the optional cosmetic feature from blocking startup, reuses existing PNG and fixed-spritesheet formats without inheriting unrelated menu semantics, and leaves later visits to Landing untouched. Accepted costs are that a valid resource which is not ready before Landing presentation falls back for that launch, and that authors are responsible for artwork contrast because no readability overlay or text adjustment is added.
