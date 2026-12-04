package com.touching.server.lesson;

import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.StandardCopyOption;
import org.springframework.beans.factory.annotation.Value;
import org.springframework.http.HttpStatus;
import org.springframework.stereotype.Component;
import org.springframework.web.server.ResponseStatusException;

/**
 * 수업 기록 파일을 디스크에 두는 곳 (결정 0023). 위치 = touching.lesson.dir (기본 ./data/lessons, git 제외).
 * 파일 형식 "TPL1"(Unity의 Core/Lesson/PoseLog.cs와 같다): 머리 16바이트 + 같은 크기의 칸 반복. 관절 좌표만 들어 있다 (영상 아님).
 * 올라온 것이 그 형식인지 머리와 크기만 확인한다. 임시 파일에 다 받은 뒤에 바꿔치기해서, 받다가 끊겨도 예전 파일이 남는다.
 */
@Component
public class RecordingStore {

    static final int HEADER = 16;

    public record Saved(long bytes, int poseVersion, long frames) {
    }

    private final Path dir;
    private final long maxBytes;

    public RecordingStore(@Value("${touching.lesson.dir:./data/lessons}") String dir,
                          @Value("${touching.lesson.max-recording-mb:200}") long maxMb) {
        this.dir = Path.of(dir).toAbsolutePath().normalize();
        this.maxBytes = maxMb * 1024 * 1024;
    }

    /** 파일 자리. 이름은 숫자와 정해진 낱말로만 만든다 (바깥에서 받은 글자를 경로에 쓰지 않는다) */
    public Path path(long lessonId, String who) {
        return dir.resolve(Long.toString(lessonId)).resolve("teacher".equals(who) ? "teacher.tpl" : "student.tpl");
    }

    public Saved save(long lessonId, String who, InputStream in) throws IOException {
        Path target = path(lessonId, who);
        Files.createDirectories(target.getParent());
        Path tmp = Files.createTempFile(target.getParent(), "upload-", ".part");
        try {
            byte[] head = new byte[HEADER];
            long total = 0;
            try (OutputStream out = Files.newOutputStream(tmp)) {
                byte[] buf = new byte[64 * 1024];
                int n;
                while ((n = in.read(buf)) > 0) {
                    for (int i = 0; i < n && total + i < HEADER; i++) head[(int) total + i] = buf[i];
                    total += n;
                    if (total > maxBytes)
                        throw new ResponseStatusException(HttpStatus.CONTENT_TOO_LARGE, "수업 기록이 너무 커요 (" + maxBytes / 1024 / 1024 + "MB까지)");
                    out.write(buf, 0, n);
                }
            }
            if (total < HEADER || head[0] != 'T' || head[1] != 'P' || head[2] != 'L' || head[3] != '1')
                throw new ResponseStatusException(HttpStatus.BAD_REQUEST, "수업 기록 파일(TPL1)이 아니에요");
            int record = (head[6] & 0xFF) | ((head[7] & 0xFF) << 8);
            if (record < 16 || (total - HEADER) % record != 0)
                throw new ResponseStatusException(HttpStatus.BAD_REQUEST, "수업 기록 파일이 중간에 잘렸어요");
            Files.move(tmp, target, StandardCopyOption.REPLACE_EXISTING);
            return new Saved(total, head[4] & 0xFF, (total - HEADER) / record);
        } finally {
            Files.deleteIfExists(tmp);
        }
    }
}
