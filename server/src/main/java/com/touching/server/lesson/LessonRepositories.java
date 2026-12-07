package com.touching.server.lesson;

import java.util.List;
import java.util.Optional;
import org.springframework.data.jpa.repository.JpaRepository;

/** 수업 쪽 표를 DB에서 읽고 쓰는 곳 (표 하나에 하나씩) */
interface LessonRepository extends JpaRepository<Lesson, Long> {
    Optional<Lesson> findFirstByRoomCodeAndEndedAtIsNullOrderByStartedAtDesc(String roomCode);

    List<Lesson> findByTeacherIdOrderByStartedAtDesc(Long teacherId);

    List<Lesson> findByIdInOrderByStartedAtDesc(List<Long> ids);
}

interface LessonMemberRepository extends JpaRepository<LessonMember, Long> {
    boolean existsByLessonIdAndAccountId(Long lessonId, Long accountId);

    List<LessonMember> findByAccountId(Long accountId);
}

interface MotionRecordingRepository extends JpaRepository<MotionRecording, Long> {
    Optional<MotionRecording> findByLessonIdAndWho(Long lessonId, String who);

    List<MotionRecording> findByLessonId(Long lessonId);
}

interface LessonCheckpointRepository extends JpaRepository<LessonCheckpoint, Long> {
    Optional<LessonCheckpoint> findByLessonIdAndSeqNo(Long lessonId, int number);

    List<LessonCheckpoint> findByLessonIdOrderBySeqNo(Long lessonId);
}

interface LessonPinRepository extends JpaRepository<LessonPin, Long> {
    List<LessonPin> findByCheckpointIdOrderByAtSec(Long checkpointId);

    void deleteByCheckpointId(Long checkpointId);
}

interface PracticeRepository extends JpaRepository<Practice, Long> {
    Optional<Practice> findByCheckpointIdAndAccountId(Long checkpointId, Long accountId);

    void deleteByCheckpointId(Long checkpointId);
}
