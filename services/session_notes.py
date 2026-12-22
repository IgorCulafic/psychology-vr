"""Private student notes for one local session.

Notes are written to the session journal and its folder only. They never enter
the conversation history, memory or prompts, so the character cannot react to them.
"""
import base64
import binascii
import os
import tempfile
import unicodedata
import uuid

SOURCES = ('typed', 'dictated')
MAX_TEXT = 2000
MAX_PAGES = 20
MAX_PNG_BYTES = 3_000_000
PNG_SIGNATURE = b'\x89PNG\r\n\x1a\n'


def _elapsed(value):
    if isinstance(value, bool) or not isinstance(value, (int, float)) or not 0 <= value < 1e6:
        raise ValueError('Note time must be a number of seconds')
    return round(float(value), 1)


def _journal(bridge, session_id):
    with bridge.lock:
        journal = bridge.sessions[session_id].journal
    if journal is None:
        raise ValueError('This session has no saved log')
    return journal


def add_note(bridge, session_id, text, source='typed', elapsed_seconds=0):
    if not isinstance(text, str):
        raise ValueError('Note must be text')
    # Keep line breaks; drop other control characters that would garble the log.
    text = ''.join(c for c in unicodedata.normalize('NFC', text)
                   if c == '\n' or unicodedata.category(c) not in ('Cc', 'Cf', 'Cs')).strip()
    if not 0 < len(text) <= MAX_TEXT:
        raise ValueError(f'Enter 1–{MAX_TEXT} characters')
    if source not in SOURCES:
        raise ValueError('Unknown note source')
    note_id = uuid.uuid4().hex
    _journal(bridge, session_id).append('student_note', note_id=note_id, source=source,
                                        elapsed_seconds=_elapsed(elapsed_seconds), text=text)
    return {'ok': True, 'note_id': note_id, 'text': text}


def remove_note(bridge, session_id, note_id):
    if not isinstance(note_id, str) or len(note_id) != 32 or any(c not in '0123456789abcdef' for c in note_id):
        raise ValueError('Unknown note')
    # The journal is append-only: record the removal instead of rewriting history.
    _journal(bridge, session_id).append('student_note_removed', note_id=note_id)
    return {'ok': True, 'note_id': note_id}


def page_paths(journal):
    return sorted(journal.path.parent.glob(journal.path.stem + '-notes-page-*.png'))


def save_page(bridge, session_id, page, png_base64):
    if isinstance(page, bool) or not isinstance(page, int) or not 1 <= page <= MAX_PAGES:
        raise ValueError(f'Note page must be 1–{MAX_PAGES}')
    if not isinstance(png_base64, str) or len(png_base64) > MAX_PNG_BYTES * 4 // 3 + 4:
        raise ValueError('Note page is too large')
    try:
        image = base64.b64decode(png_base64, validate=True)
    except (binascii.Error, ValueError) as exc:
        raise ValueError('Invalid note page') from exc
    if not image.startswith(PNG_SIGNATURE):
        raise ValueError('Note page must be a PNG image')
    journal = _journal(bridge, session_id)
    target = journal.path.with_name(f'{journal.path.stem}-notes-page-{page:02d}.png')
    temporary = None
    # The journal lock keeps an export from reading a half-replaced page.
    with journal.lock:
        first = not target.exists()
        try:
            with tempfile.NamedTemporaryFile(dir=target.parent, prefix='.notes-', suffix='.tmp', delete=False) as handle:
                temporary = handle.name
                handle.write(image)
                handle.flush()
                os.fsync(handle.fileno())
            os.replace(temporary, target)
            temporary = None
        finally:
            if temporary is not None:
                os.unlink(temporary)
    if first:
        journal.append('student_note_page', page=page, filename=target.name)
    return {'ok': True, 'page': page, 'filename': target.name}
