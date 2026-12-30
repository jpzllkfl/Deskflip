/* Moves Plasma's pointer in the tests, where there's no mouse: nudge x y */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>
#include <wayland-client.h>
#include "fake-input.h"
static struct org_kde_kwin_fake_input *in;
static void add(void *d, struct wl_registry *r, uint32_t n, const char *i, uint32_t v) { (void)d; if (!strcmp(i, "org_kde_kwin_fake_input")) in = wl_registry_bind(r, n, &org_kde_kwin_fake_input_interface, v < 4 ? v : 4); }
static void gone(void *d, struct wl_registry *r, uint32_t n) { (void)d; (void)r; (void)n; }
static const struct wl_registry_listener l = { add, gone };
int main(int c, char **a)
{
    struct wl_display *d = wl_display_connect(0); if (!d || c < 3) return 2; wl_registry_add_listener(wl_display_get_registry(d), &l, 0); wl_display_roundtrip(d); if (!in) { puts("no fake input here"); return 3; }
    org_kde_kwin_fake_input_authenticate(in, "test", "test"); org_kde_kwin_fake_input_pointer_motion_absolute(in, wl_fixed_from_int(atoi(a[1])), wl_fixed_from_int(atoi(a[2]))); wl_display_roundtrip(d); usleep(200000); return 0;
}
