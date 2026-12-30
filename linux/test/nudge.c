/* Moves Plasma's pointer in the tests, where there's no mouse: nudge x y, then any of: click, menu, to x y, down, up, key code, hold code, let code */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>
#include <fcntl.h>
#include <poll.h>
#include <sys/ioctl.h>
#include <linux/input.h>
#include <wayland-client.h>
#include "fake-input.h"
static struct org_kde_kwin_fake_input *in;
static void add(void *d, struct wl_registry *r, uint32_t n, const char *i, uint32_t v) { (void)d; if (!strcmp(i, "org_kde_kwin_fake_input")) in = wl_registry_bind(r, n, &org_kde_kwin_fake_input_interface, v < 4 ? v : 4); }
static void gone(void *d, struct wl_registry *r, uint32_t n) { (void)d; (void)r; (void)n; }
static const struct wl_registry_listener l = { add, gone };
/* nudge bridge w h: carries what DeskFlip types and points through the kernel into a KWin that has no input devices of its own. */
static int bridge(struct wl_display *d, int w, int h)
{
    struct pollfd p[64]; int n = 0, seen[256] = { 0 }, num[64], ax = 0, ay = 0, put = 0;
    for (int turn = 0; ; turn++)
    {
        if (turn % 20 == 0) for (int i = 0; i < 256 && n < 64; i++) if (!seen[i]) { char f[64], q[128] = ""; snprintf(f, 64, "/dev/input/event%d", i); int k = open(f, O_RDONLY | O_NONBLOCK); if (k < 0) continue; seen[i] = 1; ioctl(k, EVIOCGNAME(127), q); if (strncmp(q, "DeskFlip ", 9)) { close(k); continue; } printf("bridging %s\n", q); fflush(stdout); num[n] = i; p[n].fd = k; p[n++].events = POLLIN; }
        poll(p, n, 50); struct input_event e;
        for (int i = 0; i < n; i++) while (read(p[i].fd, &e, sizeof e) == sizeof e)
        {
            if (e.type == EV_ABS) { if (e.code == ABS_X) ax = e.value; else ay = e.value; put = 1; } else if (put && (e.type == EV_SYN || e.type == EV_KEY)) { put = 0; org_kde_kwin_fake_input_pointer_motion_absolute(in, wl_fixed_from_double(ax * (double)w / 65535), wl_fixed_from_double(ay * (double)h / 65535)); }
            if (e.type == EV_KEY && e.value < 2) { if (e.code >= 0x110 && e.code < 0x120) org_kde_kwin_fake_input_button(in, e.code, e.value); else org_kde_kwin_fake_input_keyboard_key(in, e.code, e.value); }
            if (e.type == EV_REL && e.code == REL_WHEEL) org_kde_kwin_fake_input_axis(in, 0, wl_fixed_from_int(-15 * e.value));
        }
        for (int i = 0; i < n; i++) if (p[i].revents & (POLLERR | POLLHUP)) { close(p[i].fd); seen[num[i]] = 0; n--; p[i] = p[n]; num[i] = num[n]; i--; }      /* gone: the number may be used again */
        if (wl_display_roundtrip(d) < 0) return 1;
    }
}
int main(int c, char **a)
{
    struct wl_display *d = wl_display_connect(0); if (!d || c < 3) return 2; wl_registry_add_listener(wl_display_get_registry(d), &l, 0); wl_display_roundtrip(d); if (!in) { puts("no fake input here"); return 3; }
    org_kde_kwin_fake_input_authenticate(in, "test", "test"); if (!strcmp(a[1], "bridge")) return bridge(d, atoi(a[2]), atoi(a[3])); org_kde_kwin_fake_input_pointer_motion_absolute(in, wl_fixed_from_int(atoi(a[1])), wl_fixed_from_int(atoi(a[2]))); wl_display_roundtrip(d); usleep(100000);
    for (int i = 3; i < c; i++)
    {
        const char *w = a[i]; int n = i + 1 < c ? atoi(a[i + 1]) : 0;
        if (!strcmp(w, "click") || !strcmp(w, "menu")) { uint32_t b = *w == 'c' ? 0x110 : 0x111; org_kde_kwin_fake_input_button(in, b, 1); wl_display_roundtrip(d); usleep(60000); org_kde_kwin_fake_input_button(in, b, 0); }
        else if (!strcmp(w, "down")) org_kde_kwin_fake_input_button(in, 0x110, 1); else if (!strcmp(w, "up")) org_kde_kwin_fake_input_button(in, 0x110, 0);
        else if (!strcmp(w, "to")) { org_kde_kwin_fake_input_pointer_motion_absolute(in, wl_fixed_from_int(n), wl_fixed_from_int(atoi(a[i + 2]))); i += 2; }
        else if (!strcmp(w, "hold") || !strcmp(w, "let")) { org_kde_kwin_fake_input_keyboard_key(in, n, *w == 'h'); i++; }
        else if (!strcmp(w, "key")) { org_kde_kwin_fake_input_keyboard_key(in, n, 1); wl_display_roundtrip(d); usleep(30000); org_kde_kwin_fake_input_keyboard_key(in, n, 0); i++; }
        wl_display_roundtrip(d); usleep(40000);
    }
    usleep(100000); return 0;
}
