# Linen Web

The product page loads the original `@hicancan/linen-ui/style.css` from the **v0.3.5** release. It is copied unchanged and runs without browser JavaScript. Its exact styles, design tokens, interaction rules and accessible component structure are used by the native HTML page. The page-only stylesheet controls layout and does not restyle the Linen button.

- Upstream release/source: [Linen UI v0.3.5](https://github.com/hicancan/linen-ui/tree/8f4bee5e99bd00f4a357d5d9f982394350e0db32)
- Package file: `package/dist/web/style.css`
- SHA-256: `2b3376689ca38d05d8788247797b016b540980629d31c8c2d30d5db01fef5902`
- License: [GNU AGPL-3.0-or-later](LICENSE)

To reproduce: check out the upstream source at the commit above, use Node.js 22 or newer, and run `node tokens/build.mjs`. The file is emitted at `dist/web/style.css`. The top-level SlideClock license continues to apply to this repository.
