<?php
// Directory guard: the API surface is subscribe/confirm/unsubscribe/notify-release/admin only.
http_response_code(403);
exit("Forbidden");
